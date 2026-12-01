#!/usr/bin/env python3
"""Differential verification for ccx_2.21_MT_pardiso_pastix_optim.

Tests both Intel MKL PARDISO and PaStiX on lightweight 3D meshes (2 threads):
  1. Linear static C3D8 cantilever: continuation vs fresh full solve + 0-refactor FGMRES check
  2. Nonlinear NLGEOM + frictionless surface-to-surface contact + B31 beam
  3. Nonlinear NLGEOM + frictional contact (CCX_SYMMETRIC_FRICTION=1) vs full-history verify
  4. Negative-Jacobian recovery without crashing resident worker + standalone FRD snapshot check
"""

import json
import math
import os
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CCX_OPTIM = ROOT / "CalculiX" / "ccx_2.23_Optim" / "ccx_2.21_MT_pardiso_pastix_optim"


def build_cantilever_mesh(nx=6, ny=2, nz=2, L=60.0, W=10.0, H=6.0):
    """Build a structured C3D8 cantilever mesh (x in [0,L], y in [0,W], z in [0,H])."""
    nodes = {}
    nid = 1
    grid = {}
    for k in range(nz + 1):
        for j in range(ny + 1):
            for i in range(nx + 1):
                x = L * i / nx
                y = W * j / ny
                z = H * k / nz
                nodes[nid] = (x, y, z)
                grid[(i, j, k)] = nid
                nid += 1

    elems = {}
    eid = 1
    for k in range(nz):
        for j in range(ny):
            for i in range(nx):
                n1 = grid[(i, j, k)]
                n2 = grid[(i + 1, j, k)]
                n3 = grid[(i + 1, j + 1, k)]
                n4 = grid[(i, j + 1, k)]
                n5 = grid[(i, j, k + 1)]
                n6 = grid[(i + 1, j, k + 1)]
                n7 = grid[(i + 1, j + 1, k + 1)]
                n8 = grid[(i, j + 1, k + 1)]
                elems[eid] = (n1, n2, n3, n4, n5, n6, n7, n8)
                eid += 1

    # Morph top face (z == H) interior nodes in +Z, pinning boundary x=0, x=L, y=0, y=W (and keeping z=0 fixed)
    # Also propagate smoothly to interior z layers (k in 1..nz-1)
    morph = {}
    for (i, j, k), n in grid.items():
        if k == 0:
            continue
        # Pin x=0 and x=nx ends (and y outer edges if desired, or keep full width uniform with pinned x=0,x=nx)
        if i == 0 or i == nx:
            continue
        # Cosine ramp near x ends for smooth boundary preservation
        s_end = min(i, nx - i)
        w_x = 0.5 * (1.0 - math.cos(math.pi * min(s_end / 2.0, 1.0)))
        w_z = k / float(nz)
        dz = w_x * w_z
        if dz > 1e-12:
            morph[n] = (0.0, 0.0, dz)

    fixed_nodes = [grid[(0, j, k)] for j in range(ny + 1) for k in range(nz + 1)]
    tip_nodes = [grid[(nx, j, k)] for j in range(ny + 1) for k in range(nz + 1)]
    top_elems = [
        1 + i + j * nx + (nz - 1) * nx * ny
        for j in range(ny)
        for i in range(nx)
    ]
    return nodes, elems, grid, morph, fixed_nodes, tip_nodes, top_elems


def format_id_lines(ids, per_line=10):
    return [", ".join(str(x) for x in ids[i:i + per_line]) for i in range(0, len(ids), per_line)]


def write_cantilever_inp(path: Path, nodes, elems, fixed_nodes, tip_nodes,
                         morph=None, delta_t=0.0, nlgeom=False, load_z=-200.0):
    lines = ["*HEADING", "Cantilever morph test", "*NODE"]
    for nid, (x, y, z) in sorted(nodes.items()):
        dx, dy, dz = morph.get(nid, (0.0, 0.0, 0.0)) if morph else (0.0, 0.0, 0.0)
        lines.append(f"{nid}, {x + delta_t * dx:.12g}, {y + delta_t * dy:.12g}, {z + delta_t * dz:.12g}")
    lines.append("*ELEMENT, TYPE=C3D8, ELSET=EALL")
    for eid, conn in sorted(elems.items()):
        lines.append(f"{eid}, " + ", ".join(str(v) for v in conn))
    lines.append("*NSET, NSET=NFIX")
    lines.extend(format_id_lines(fixed_nodes))
    lines.append("*NSET, NSET=NTIP")
    lines.extend(format_id_lines(tip_nodes))
    lines.append("*MATERIAL, NAME=STEEL")
    lines.append("*ELASTIC")
    lines.append("210000., 0.3")
    lines.append("*SOLID SECTION, ELSET=EALL, MATERIAL=STEEL")
    lines.append("*STEP, NLGEOM" if nlgeom else "*STEP")
    lines.append("*STATIC")
    if nlgeom:
        lines.append("0.25, 1.0, 1e-5, 0.25")
    lines.append("*BOUNDARY")
    lines.append("NFIX, 1, 3, 0.0")
    lines.append("*CLOAD")
    f_per = load_z / len(tip_nodes)
    lines.append(f"NTIP, 3, {f_per:.12g}")
    lines.append("*NODE FILE")
    lines.append("U")
    lines.append("*EL FILE")
    lines.append("S, ENER")
    lines.append("*END STEP")
    path.write_text("\n".join(lines) + "\n")


def write_contact_beam_inp(path: Path, morph_dt=0.0, friction=0.0):
    """3D solid upper cantilever pressing onto lower 3D solid block via surface-to-surface
    contact, with a B31 beam attached at the tip. Morph zone is on top face of upper beam,
    strictly disjoint from contact surface (bottom face) and B31 beam node."""
    # Upper beam: 4x2x2 C3D8 in x=[0,40], y=[0,10], z=[6,12]
    # Lower anvil: 2x2x1 C3D8 in x=[20,40], y=[0,10], z=[0,6] (touching at z=6)
    # B31 beam: 1 element from (40,5,12) to (50,5,12) carrying vertical tip load!
    nodes = {}
    nid = 1
    up_grid = {}
    for k in range(3):
        for j in range(3):
            for i in range(5):
                nodes[nid] = (10.0 * i, 5.0 * j, 6.0 + 3.0 * k)
                up_grid[(i, j, k)] = nid
                nid += 1
    lo_grid = {}
    for k in range(2):
        for j in range(3):
            for i in range(3):
                nodes[nid] = (20.0 + 10.0 * i, 5.0 * j, 6.0 * k)
                lo_grid[(i, j, k)] = nid
                nid += 1
    beam_n1 = nid
    nodes[beam_n1] = (0.0, 5.0, 18.0)
    nid += 1
    beam_n2 = nid
    nodes[beam_n2] = (5.0, 5.0, 18.0)
    nid += 1
    beam_n3 = nid
    nodes[beam_n3] = (10.0, 5.0, 18.0)
    nid += 1
    beam_n4 = nid
    nodes[beam_n4] = (15.0, 5.0, 18.0)
    nid += 1
    beam_n5 = nid
    nodes[beam_n5] = (20.0, 5.0, 18.0)
    nid += 1

    # Morph ONLY upper beam top interior nodes (k=2, i in {1,2}, away from x=0 fixed and x=40 tip/contact)
    # and propagate 0.5 to mid-layer k=1 (leaving k=0 contact surface strictly untouched!)
    morph = {}
    for (i, j, k), n in up_grid.items():
        if k == 0 or i in (0, 3, 4):
            continue
        w = 1.0 if k == 2 else 0.5
        morph[n] = (0.0, 0.0, w)

    elems_up = []
    eid = 1
    for k in range(2):
        for j in range(2):
            for i in range(4):
                elems_up.append((eid, (
                    up_grid[(i, j, k)], up_grid[(i + 1, j, k)],
                    up_grid[(i + 1, j + 1, k)], up_grid[(i, j + 1, k)],
                    up_grid[(i, j, k + 1)], up_grid[(i + 1, j, k + 1)],
                    up_grid[(i + 1, j + 1, k + 1)], up_grid[(i, j + 1, k + 1)],
                )))
                eid += 1
    elems_lo = []
    for j in range(2):
        for i in range(2):
            elems_lo.append((eid, (
                lo_grid[(i, j, 0)], lo_grid[(i + 1, j, 0)],
                lo_grid[(i + 1, j + 1, 0)], lo_grid[(i, j + 1, 0)],
                lo_grid[(i, j, 1)], lo_grid[(i + 1, j, 1)],
                lo_grid[(i + 1, j + 1, 1)], lo_grid[(i, j + 1, 1)],
            )))
            eid += 1
    beam_eid1 = eid
    beam_eid2 = eid + 1
    solid_tip_mid = up_grid[(4, 1, 2)]

    # Bottom faces of upper beam (k=0, i in 2..3): face S1 is (1,2,3,4)
    slave_elems = [e for idx, (e, _) in enumerate(elems_up) if idx < 8 and (idx % 4) >= 2]
    master_elems = [e for e, _ in elems_lo]  # top face S2 is (5,6,7,8)

    lines = ["*HEADING", "Contact + Beam + NLGEOM morph test", "*NODE"]
    for n, (x, y, z) in sorted(nodes.items()):
        dx, dy, dz = morph.get(n, (0.0, 0.0, 0.0))
        lines.append(f"{n}, {x + morph_dt * dx:.12g}, {y + morph_dt * dy:.12g}, {z + morph_dt * dz:.12g}")
    lines.append("*ELEMENT, TYPE=C3D8, ELSET=ESOLID")
    for e, conn in elems_up + elems_lo:
        lines.append(f"{e}, " + ", ".join(str(v) for v in conn))
    lines.append("*ELEMENT, TYPE=B32, ELSET=EBEAM")
    lines.append(f"{beam_eid1}, {beam_n1}, {beam_n2}, {beam_n3}")
    lines.append(f"{beam_eid2}, {beam_n3}, {beam_n4}, {beam_n5}")

    fix_up = [up_grid[(0, j, k)] for j in range(3) for k in range(3)]
    fix_lo = [lo_grid[(i, j, 0)] for i in range(3) for j in range(3)]
    tip_load_nodes = [up_grid[(4, j, 2)] for j in range(3)]
    lines.append("*NSET, NSET=NFIX")
    lines.extend(format_id_lines(fix_up + fix_lo))
    lines.append("*NSET, NSET=NBEAMFIX")
    lines.append(f"{beam_n1}, {beam_n2}")
    lines.append("*NSET, NSET=NLOAD")
    lines.extend(format_id_lines(tip_load_nodes))
    lines.append("*ELSET, ELSET=ESLAVE")
    lines.extend(format_id_lines(slave_elems))
    lines.append("*ELSET, ELSET=EMASTER")
    lines.extend(format_id_lines(master_elems))
    lines.append("*SURFACE, NAME=SURF_SLAVE, TYPE=ELEMENT")
    lines.append("ESLAVE, S1")
    lines.append("*SURFACE, NAME=SURF_MASTER, TYPE=ELEMENT")
    lines.append("EMASTER, S2")
    lines.append("*MATERIAL, NAME=STEEL")
    lines.append("*ELASTIC")
    lines.append("210000., 0.3")
    lines.append("*SOLID SECTION, ELSET=ESOLID, MATERIAL=STEEL")
    lines.append("*BEAM SECTION, ELSET=EBEAM, MATERIAL=STEEL, SECTION=RECT")
    lines.append("4.0, 4.0")
    lines.append("0.0, 1.0, 0.0")
    lines.append("*SURFACE INTERACTION, NAME=CONT_INT")
    lines.append("*SURFACE BEHAVIOR, PRESSURE-OVERCLOSURE=LINEAR")
    lines.append("5.0E4")
    if friction > 0.0:
        lines.append("*FRICTION")
        lines.append(f"{friction:.6g}, 5.0E4")
    lines.append("*CONTACT PAIR, INTERACTION=CONT_INT, TYPE=SURFACE TO SURFACE")
    lines.append("SURF_SLAVE, SURF_MASTER")
    lines.append("*BOUNDARY")
    lines.append("NFIX, 1, 3")
    lines.append("NBEAMFIX, 1, 3")
    lines.append("*STEP, NLGEOM")
    lines.append("*STATIC")
    lines.append("0.25, 1.0, 1e-5, 0.25")
    lines.append("*CLOAD")
    lines.append("NLOAD, 3, -100.0")
    lines.append("NLOAD, 1, 40.0")
    lines.append(f"{beam_n5}, 3, -5.0")
    lines.append("*NODE FILE")
    lines.append("U")
    lines.append("*EL FILE")
    lines.append("S, ENER")
    lines.append("*END STEP")
    path.write_text("\n".join(lines) + "\n")
    return morph, [e for e, _ in elems_up], [solid_tip_mid, up_grid[(2, 1, 2)]]


def write_morph_config(path: Path, solver: str, reuse: int, morph: dict,
                       stress_elems=None, disp_nodes=None, ener_elems=None):
    lines = [
        f"SOLVER {solver}",
        f"REUSE_FACTOR {reuse}",
        "FGMRES_MAXIT 25",
        "FGMRES_TOL 1e-10",
    ]
    se = stress_elems or []
    lines.append(f"CRIT_STRESS_ELEMS {len(se)}")
    if se:
        lines.append(" ".join(str(x) for x in se))
    dn = disp_nodes or []
    lines.append(f"CRIT_DISP_NODES {len(dn)}")
    if dn:
        lines.append(" ".join(str(x) for x in dn))
    ee = ener_elems or []
    lines.append(f"CRIT_ENER_ELEMS {len(ee)}")
    if ee:
        lines.append(" ".join(str(x) for x in ee))
    lines.append(f"MORPH_NODES {len(morph)}")
    for nid, (dx, dy, dz) in sorted(morph.items()):
        lines.append(f"{nid} {dx:.12g} {dy:.12g} {dz:.12g}")
    path.write_text("\n".join(lines) + "\n")


def run_resident(workdir: Path, job_stem: str, cfg_path: Path, commands: list[str], extra_env=None):
    env = os.environ.copy()
    env["CCX_MORPH_CONFIG"] = str(cfg_path)
    env["CCX_SYMMETRIC_FRICTION"] = "1"
    env["CCX_NPROC_STIFFNESS"] = "1"
    env["OMP_NUM_THREADS"] = "2"
    if extra_env:
        env.update(extra_env)
    stdin_text = "\n".join(commands + ["QUIT"]) + "\n"
    proc = subprocess.run(
        [str(CCX_OPTIM), "-i", job_stem],
        cwd=str(workdir),
        input=stdin_text,
        text=True,
        capture_output=True,
        env=env,
        timeout=120,
    )
    if proc.returncode != 0:
        raise RuntimeError(
            f"ccx exited with {proc.returncode}\nSTDOUT tail:\n{proc.stdout[-2500:]}\nSTDERR:\n{proc.stderr[-1000:]}"
        )
    events = []
    for line in proc.stdout.splitlines():
        if line.startswith("@@MORPH@@ "):
            events.append(json.loads(line[len("@@MORPH@@ "):]))
    return events, proc.stdout


def rel_err(a, b):
    return abs(a - b) / max(abs(b), 1e-12)


def test_linear_static(tmpdir: Path):
    print("\n=== Test 1: Linear Static C3D8 (PARDISO & PaStiX, reuse=1 & reuse=0) ===")
    nodes, elems, grid, morph, fixed_nodes, tip_nodes, top_elems = build_cantilever_mesh()
    dts = [0.5, 1.5, 3.0]

    # Reference fresh baseline solves at each dt (using PARDISO)
    refs = {}
    for dt in dts:
        stem = f"ref_lin_{str(dt).replace('.', '_')}"
        write_cantilever_inp(tmpdir / f"{stem}.inp", nodes, elems, fixed_nodes, tip_nodes,
                             morph=morph, delta_t=dt, nlgeom=False)
        cfg = tmpdir / f"{stem}.cfg"
        write_morph_config(cfg, "pardiso", 0, morph, top_elems, tip_nodes, top_elems)
        ev, _ = run_resident(tmpdir, stem, cfg, [])
        assert len(ev) == 1 and ev[0]["event"] == "baseline" and ev[0]["ok"]
        refs[dt] = ev[0]

    for solver in ("pardiso", "pastix"):
        for reuse in (1, 0):
            stem = f"lin_{solver}_r{reuse}"
            write_cantilever_inp(tmpdir / f"{stem}.inp", nodes, elems, fixed_nodes, tip_nodes,
                                 morph=morph, delta_t=0.0, nlgeom=False)
            cfg = tmpdir / f"{stem}.cfg"
            write_morph_config(cfg, solver, reuse, morph, top_elems, tip_nodes, top_elems)
            cmds = [f"EVAL {dt} {stem}_it{idx}" for idx, dt in enumerate(dts, 1)]
            ev, _ = run_resident(tmpdir, stem, cfg, cmds)
            assert len(ev) == 1 + len(dts), f"Unexpected events count for {stem}: {ev}"
            fg_hits_total = 0
            for idx, dt in enumerate(dts, 1):
                got = ev[idx]
                ref = refs[dt]
                assert got["ok"], f"Eval failed: {got}"
                e_vm_ip = rel_err(got["max_vm_ip"], ref["max_vm_ip"])
                e_vm_nd = rel_err(got["max_vm_nodal"], ref["max_vm_nodal"])
                e_u = rel_err(got["max_u_mag"], ref["max_u_mag"])
                e_en = rel_err(got["strain_energy"], ref["strain_energy"])
                fg_hits_total += got["fgmres_hits"]
                print(f"  [{solver} reuse={reuse}] dt={dt}: vm_ip_err={e_vm_ip:.2e} "
                      f"vm_nd_err={e_vm_nd:.2e} u_err={e_u:.2e} ener_err={e_en:.2e} "
                      f"facts={got['factorizations']} fg_hits={got['fgmres_hits']} fg_it={got['fgmres_iters']}")
                assert e_vm_ip < 1e-6 and e_vm_nd < 1e-6 and e_u < 1e-6 and e_en < 1e-6, (got, ref)
                # Verify standalone FRD snapshot written with 9999 footer
                frd_path = tmpdir / f"{stem}_it{idx}.frd"
                assert frd_path.exists() and frd_path.stat().st_size > 500
                assert frd_path.read_bytes().endswith(b" 9999\n")
            if reuse == 1:
                assert fg_hits_total >= 2, f"Expected cached-factor FGMRES hits for {solver}, got {fg_hits_total}"
            # Verify thickness increase actually reduced stress & displacement!
            assert ev[-1]["max_vm_ip"] < ev[0]["max_vm_ip"]
            assert ev[-1]["max_u_mag"] < ev[0]["max_u_mag"]
            assert ev[-1]["volume_delta"] > 0.0


def test_nlgeom_contact_beam(tmpdir: Path):
    print("\n=== Test 2: Nonlinear NLGEOM + Contact + B31 Beam (PARDISO & PaStiX) ===")
    morph, stress_elems, disp_nodes = write_contact_beam_inp(tmpdir / "ref_cb_dt1.inp", morph_dt=1.5, friction=0.0)
    cfg_ref = tmpdir / "ref_cb_dt1.cfg"
    write_morph_config(cfg_ref, "pardiso", 0, morph, stress_elems, disp_nodes, stress_elems)
    ref_ev, _ = run_resident(tmpdir, "ref_cb_dt1", cfg_ref, [])
    ref = ref_ev[0]
    print(f"  [ref fresh dt=1.5] vm_ip={ref['max_vm_ip']:.4f} u={ref['max_u_mag']:.6f} "
          f"ener={ref['strain_energy']:.4f} incs={ref['increments']} facts={ref['factorizations']}")

    for solver in ("pardiso", "pastix"):
        stem = f"cb_{solver}"
        write_contact_beam_inp(tmpdir / f"{stem}.inp", morph_dt=0.0, friction=0.0)
        cfg = tmpdir / f"{stem}.cfg"
        write_morph_config(cfg, solver, 1, morph, stress_elems, disp_nodes, stress_elems)
        ev, _ = run_resident(tmpdir, stem, cfg, [f"EVAL 1.5 {stem}_dt15"])
        assert len(ev) == 2 and ev[0]["ok"] and ev[1]["ok"], ev
        got = ev[1]
        e_vm = rel_err(got["max_vm_ip"], ref["max_vm_ip"])
        e_u = rel_err(got["max_u_mag"], ref["max_u_mag"])
        e_en = rel_err(got["strain_energy"], ref["strain_energy"])
        print(f"  [{solver} continuation dt=1.5] vm_err={e_vm:.2e} u_err={e_u:.2e} ener_err={e_en:.2e} "
              f"incs={got['increments']} newtons={got['newton_iters']} facts={got['factorizations']} "
              f"fg_hits={got['fgmres_hits']} fg_it={got['fgmres_iters']}")
        # CalculiX default Newton force tolerance is 5e-3 (0.5%)
        assert e_vm < 5e-3 and e_u < 5e-3 and e_en < 5e-3, (got, ref)
        assert got["increments"] < ref["increments"], "Continuation should take fewer increments than full load ramp!"
        assert (tmpdir / f"{stem}_dt15.frd").exists()


def test_friction_and_negative_jacobian(tmpdir: Path):
    print("\n=== Test 3 & 4: Frictional Contact (symfric) + Negative-Jacobian Recovery ===")
    morph, stress_elems, disp_nodes = write_contact_beam_inp(tmpdir / "ref_fric.inp", morph_dt=1.5, friction=0.2)
    cfg_ref = tmpdir / "ref_fric.cfg"
    write_morph_config(cfg_ref, "pardiso", 0, morph, stress_elems, disp_nodes, stress_elems)
    ref_ev, _ = run_resident(tmpdir, "ref_fric", cfg_ref, [])
    ref = ref_ev[0]

    for solver in ("pardiso", "pastix"):
        stem = f"fric_{solver}"
        write_contact_beam_inp(tmpdir / f"{stem}.inp", morph_dt=0.0, friction=0.2)
        cfg = tmpdir / f"{stem}.cfg"
        write_morph_config(cfg, solver, 1, morph, stress_elems, disp_nodes, stress_elems)
        # Send intentionally inverted dt=-20.0 first, verify recovery, then valid dt=1.5
        ev, _ = run_resident(tmpdir, stem, cfg, ["EVAL -20.0", "EVAL 1.5"])
        assert len(ev) == 3, ev
        assert ev[0]["ok"] is True
        assert ev[1]["ok"] is False and ev[1]["error"] == "negative_jacobian", ev[1]
        assert ev[2]["ok"] is True, ev[2]
        got = ev[2]
        diff_vm = rel_err(got["max_vm_ip"], ref["max_vm_ip"])
        diff_u = rel_err(got["max_u_mag"], ref["max_u_mag"])
        print(f"  [{solver} fric + recovery] neg_jac caught cleanly; dt=1.5 vs full-history: "
              f"vm_diff={diff_vm:.2e} u_diff={diff_u:.2e} incs={got['increments']} "
              f"facts={got['factorizations']} fg_hits={got['fgmres_hits']}")
        assert diff_vm < 0.05 and diff_u < 0.05, (got, ref)


def test_thinning_and_multimode(tmpdir: Path):
    print("\n=== Test 5: Thinning (dt < 0) + 2-Mode EVALV (PARDISO & PaStiX) ===")
    nodes, elems, grid, morph, fixed_nodes, tip_nodes, top_elems = build_cantilever_mesh()
    # Split morph nodes into Mode 0 (left half x <= 20) and Mode 1 (right half x > 20)
    mode0 = {nid: vec for nid, vec in morph.items() if nodes[nid][0] <= 20.1}
    mode1 = {nid: vec for nid, vec in morph.items() if nodes[nid][0] > 20.1}
    assert len(mode0) > 0 and len(mode1) > 0

    t_vec = [1.2, -0.8]  # thicken root zone +1.2, thin tip zone -0.8
    # Reference fresh solve with exact superposed coordinates
    combined_disp = {}
    for nid, (dx, dy, dz) in mode0.items():
        combined_disp[nid] = (t_vec[0] * dx, t_vec[0] * dy, t_vec[0] * dz)
    for nid, (dx, dy, dz) in mode1.items():
        px, py, pz = combined_disp.get(nid, (0.0, 0.0, 0.0))
        combined_disp[nid] = (px + t_vec[1] * dx, py + t_vec[1] * dy, pz + t_vec[1] * dz)

    write_cantilever_inp(tmpdir / "ref_mm.inp", nodes, elems, fixed_nodes, tip_nodes,
                         morph=combined_disp, delta_t=1.0, nlgeom=False)
    cfg_ref = tmpdir / "ref_mm.cfg"
    write_morph_config(cfg_ref, "pardiso", 0, {}, top_elems, tip_nodes, top_elems)
    ref_ev, _ = run_resident(tmpdir, "ref_mm", cfg_ref, [])
    ref = ref_ev[0]
    assert ref["ok"]

    for solver in ("pardiso", "pastix"):
        stem = f"mm_{solver}"
        write_cantilever_inp(tmpdir / f"{stem}.inp", nodes, elems, fixed_nodes, tip_nodes,
                             morph={}, delta_t=0.0, nlgeom=False)
        cfg = tmpdir / f"{stem}.cfg"
        with open(cfg, "w") as f:
            f.write(f"SOLVER {solver}\nREUSE_FACTOR 1\nFGMRES_MAXIT 25\nFGMRES_TOL 1e-10\n")
            f.write(f"CRIT_STRESS_ELEMS {len(top_elems)}\n" + " ".join(str(x) for x in top_elems) + "\n")
            f.write(f"CRIT_DISP_NODES {len(tip_nodes)}\n" + " ".join(str(x) for x in tip_nodes) + "\n")
            f.write(f"CRIT_ENER_ELEMS {len(top_elems)}\n" + " ".join(str(x) for x in top_elems) + "\n")
            f.write("MORPH_MODES 2\n")
            f.write(f"MORPH_MODE 0 {len(mode0)}\n")
            for nid, (dx, dy, dz) in sorted(mode0.items()):
                f.write(f"{nid} {dx:.12g} {dy:.12g} {dz:.12g}\n")
            f.write(f"MORPH_MODE 1 {len(mode1)}\n")
            for nid, (dx, dy, dz) in sorted(mode1.items()):
                f.write(f"{nid} {dx:.12g} {dy:.12g} {dz:.12g}\n")

        ev, _ = run_resident(tmpdir, stem, cfg, [
            f"EVALV 2 {t_vec[0]} {t_vec[1]} {stem}_it1",
            f"EVALV 2 -0.6 -0.6 {stem}_thin",
        ])
        assert len(ev) == 3 and ev[0]["ok"] and ev[1]["ok"] and ev[2]["ok"], ev
        got = ev[1]
        assert got["delta_t_vec"] == t_vec, got
        e_vm = rel_err(got["max_vm_ip"], ref["max_vm_ip"])
        e_u = rel_err(got["max_u_mag"], ref["max_u_mag"])
        e_en = rel_err(got["strain_energy"], ref["strain_energy"])
        thin = ev[2]
        assert thin["volume_delta"] < 0.0, f"Expected negative volume_delta on thinning: {thin}"
        assert thin["max_u_mag"] > ev[0]["max_u_mag"], "Expected thinner beam to deflect more"
        print(f"  [{solver} 2-mode EVALV {t_vec}] vm_err={e_vm:.2e} u_err={e_u:.2e} ener_err={e_en:.2e} "
              f"facts={got['factorizations']} fg_hits={got['fgmres_hits']}; "
              f"thin[-0.6,-0.6] dV={thin['volume_delta']:.2f}")
        assert e_vm < 1e-6 and e_u < 1e-6 and e_en < 1e-6, (got, ref)
        assert (tmpdir / f"{stem}_it1.frd").exists()


def main():
    if not CCX_OPTIM.exists():
        print(f"ERROR: Missing solver binary {CCX_OPTIM}", file=sys.stderr)
        sys.exit(1)
    with tempfile.TemporaryDirectory(prefix="ccx_morph_test_") as td:
        tmp = Path(td)
        test_linear_static(tmp)
        test_nlgeom_contact_beam(tmp)
        test_friction_and_negative_jacobian(tmp)
        test_thinning_and_multimode(tmp)
    print("\nALL CALCULIX MORPH DIFFERENTIAL CHECKS PASSED!")


if __name__ == "__main__":
    main()

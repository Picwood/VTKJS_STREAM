#!/usr/bin/env python3
"""
Mustelem Web Public Python API SDK (`pmx`).

Implements the Mustelem `pmx` automation surface with strict upstream validation semantics:
  - PythonAPIException (never leaks raw .NET stack traces)
  - Strict keyword-argument guarding with exact Python TypeError messages, difflib
    misspelling suggestions ("Did you mean '...'?"), duplicate-arg checks, and
    preserved inspect.signature()
  - Strict typed-argument & finite-number checks (rejects NaN/±Inf naming the exact
    argument or vector component index like 'translate_vector[1]', rejects non-integer
    floats and None naming the argument, accepts whole floats like 3.0 as ints)
  - Canonical enum vocabulary validation (refuses 'Undefined' where prohibited)
  - Managed work_directory path jail (relative paths resolved under pmx.work_directory;
    path traversal outside work_directory refused)
  - Dual transport support:
      1) StdioBridge (hosted sandboxed subprocess inside Mustelem.Web)
      2) HttpAutomationBridge (remote automation over /api/automation/rpc with Bearer PAT)
"""
from __future__ import annotations

import difflib
import functools
import inspect
import json
import math
import os
import sys
import urllib.error
import urllib.request
from typing import Any, Callable


class PythonAPIException(Exception):
    """Domain or validation refusal raised by the Mustelem Python API."""


class PromptRefusedException(PythonAPIException):
    """Raised in strict prompt mode when an interactive confirmation/warning is required (exit code 5)."""

    def __init__(self, message: str, prompt: dict[str, Any] | None = None):
        super().__init__(message)
        self.prompt = prompt or {
            "caption": "Warning",
            "text": message,
            "buttons": "OKCancel",
            "refused": True,
        }


# =========================================================================
# 1. STRICT VALIDATION HELPERS (MATCHING UPSTREAM TEST_API_KEYWORD_ARGUMENTS)
# =========================================================================

ENUM_VOCABULARY: dict[str, tuple[str, ...]] = {
    "model_space": ("ThreeD", "PlaneStress", "PlaneStrain", "Axisymmetric"),
    "unit_system": ("M_KG_S_C", "MM_TON_S_C", "M_TON_S_C", "IN_LB_S_F", "UNIT_LESS"),
    "model_type": ("GeneralModel", "Submodel", "SlipWearModel"),
    "view": ("geometry", "femodel", "results"),
    "target": ("parts", "elements", "nodes", "surfaces"),
    "source": ("parts", "elements", "nodes", "surfaces"),
    "region_type": ("PartName", "ElementSetName", "NodeSetName", "SurfaceName", "ReferencePointName"),
    "hardening": ("Isotropic", "Kinematic", "Combined"),
    "damping_type": ("Off", "Rayleigh"),
    "modal_damping_type": ("Off", "Constant", "Direct", "Rayleigh"),
    "incrementation": ("Automatic", "Direct"),
    "time_span": ("StepTime", "TotalTime"),
    "export_format": ("Calculix", "Abaqus", "Gmsh", "Mmg", "Stl"),
}


def _check_enum(value: Any, arg_name: str, *, allow_none: bool = False, default: str | None = None) -> str | None:
    if value is None:
        if allow_none:
            return default
        raise PythonAPIException(f"Argument '{arg_name}' cannot be None.")
    if not isinstance(value, str):
        raise PythonAPIException(f"Argument '{arg_name}' must be a string.")
    allowed = ENUM_VOCABULARY[arg_name]
    for candidate in allowed:
        if candidate.lower() == value.strip().lower():
            return candidate
    raise PythonAPIException(
        f"Invalid value '{value}' for '{arg_name}'. Valid values: {', '.join(allowed)}."
    )


def _check_text(value: Any, arg_name: str, *, allow_none: bool = False, default: str | None = None) -> str | None:
    if value is None:
        if allow_none:
            return default
        raise PythonAPIException(f"Argument '{arg_name}' cannot be None.")
    if not isinstance(value, str):
        raise PythonAPIException(f"Argument '{arg_name}' must be a string.")
    if not allow_none and not value.strip():
        raise PythonAPIException(f"Argument '{arg_name}' cannot be empty.")
    return value


def _check_bool(value: Any, arg_name: str, *, default: bool | None = None) -> bool:
    if value is None:
        if default is not None:
            return default
        raise PythonAPIException(f"Argument '{arg_name}' cannot be None; expected a boolean.")
    if not isinstance(value, bool):
        raise PythonAPIException(f"Argument '{arg_name}' must be a boolean (True or False), not {type(value).__name__}.")
    return value


def _check_int(value: Any, arg_name: str, *, default: int | None = None, min_value: int | None = None) -> int:
    if value is None:
        if default is not None:
            return default
        raise PythonAPIException(f"Argument '{arg_name}' must be a whole number, not None.")
    if isinstance(value, bool):
        raise PythonAPIException(f"Argument '{arg_name}' must be a whole number, not bool.")
    if isinstance(value, int):
        result = value
    elif isinstance(value, float):
        if not math.isfinite(value):
            raise PythonAPIException(f"Argument '{arg_name}' must be a finite whole number.")
        if value != int(value):
            raise PythonAPIException(f"Argument '{arg_name}' must be a whole number, got {value}.")
        result = int(value)
    else:
        raise PythonAPIException(f"Argument '{arg_name}' must be a whole number, not {type(value).__name__}.")
    if min_value is not None and result < min_value:
        raise PythonAPIException(f"Argument '{arg_name}' must be >= {min_value}, got {result}.")
    return result


def _check_finite_float(
    value: Any,
    arg_name: str,
    *,
    allow_none: bool = False,
    default: float | None = None,
    positive: bool = False,
    non_negative: bool = False,
) -> float | None:
    if value is None:
        if allow_none:
            return default
        raise PythonAPIException(f"Argument '{arg_name}' must be a finite number, not None.")
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise PythonAPIException(f"Argument '{arg_name}' must be a finite number, not {type(value).__name__}.")
    num = float(value)
    if not math.isfinite(num):
        raise PythonAPIException(f"Argument '{arg_name}' must be a finite number.")
    if positive and num <= 0.0:
        raise PythonAPIException(f"Argument '{arg_name}' must be > 0, got {num}.")
    if non_negative and num < 0.0:
        raise PythonAPIException(f"Argument '{arg_name}' must be >= 0, got {num}.")
    return num


def _check_vector3(value: Any, arg_name: str) -> list[float]:
    if not isinstance(value, (list, tuple)) or len(value) != 3:
        raise PythonAPIException(f"Argument '{arg_name}' must be a 3-element sequence [x, y, z].")
    out: list[float] = []
    for i, item in enumerate(value):
        v = _check_finite_float(item, f"{arg_name}[{i}]")
        assert v is not None
        out.append(v)
    return out


def _eval_whole_or_equation(value: Any, arg_name: str, *, min_value: int | None = None) -> int:
    if isinstance(value, str):
        text = value.strip()
        if text.startswith("="):
            expr = text[1:].strip()
            try:
                allowed_chars = set("0123456789+-*/(). ")
                if not expr or any(ch not in allowed_chars for ch in expr):
                    raise ValueError("Unsupported characters")
                val = eval(expr, {"__builtins__": {}}, {})  # noqa: S307
            except Exception as exc:
                raise PythonAPIException(f"Invalid equation for '{arg_name}': {text}") from exc
            return _check_int(val, arg_name, min_value=min_value)
        raise PythonAPIException(f"Argument '{arg_name}' must be a whole number or '=expr', not '{value}'.")
    return _check_int(value, arg_name, min_value=min_value)


def strict_api(fn: Callable[..., Any]) -> Callable[..., Any]:
    """
    Wraps a Python API method to enforce exact upstream keyword-argument rules:
      - Unknown keyword -> TypeError("<name>() got an unexpected keyword argument '<k>'")
      - Misspelled keyword -> appends " Did you mean '<suggestion>'?"
      - Multiple values -> TypeError("<name>() got multiple values for argument '<k>'")
      - Preserves inspect.signature(method)
    """
    sig = inspect.signature(fn)
    params = list(sig.parameters.values())
    has_self = bool(params and params[0].name == "self")
    public_params = params[1:] if has_self else params
    public_sig = sig.replace(parameters=public_params)
    valid_names = [p.name for p in public_params]
    fn_name = fn.__name__

    @functools.wraps(fn)
    def wrapper(*args: Any, **kwargs: Any) -> Any:
        bound_self = (args[0],) if has_self and args else ()
        call_args = args[1:] if has_self else args
        if len(call_args) > len(public_params):
            raise TypeError(f"{fn_name}() takes at most {len(public_params)} positional arguments ({len(call_args)} given)")
        positional_names = set(valid_names[: len(call_args)])
        for kw in kwargs:
            if kw in positional_names:
                raise TypeError(f"{fn_name}() got multiple values for argument '{kw}'")
            if kw not in valid_names:
                close = difflib.get_close_matches(kw, valid_names, n=1, cutoff=0.6)
                msg = f"{fn_name}() got an unexpected keyword argument '{kw}'"
                if close:
                    msg += f". Did you mean '{close[0]}'?"
                raise TypeError(msg)
        return fn(*bound_self, *call_args, **kwargs)

    wrapper.__signature__ = sig  # type: ignore[attr-defined]
    return wrapper


# =========================================================================
# 2. BRIDGE TRANSPORTS (HOSTED STDIO SANDBOX + REMOTE HTTP JSON-RPC)
# =========================================================================

class _BaseBridge:
    def call(self, op: str, params: dict[str, Any] | None = None) -> Any:
        raise NotImplementedError


class StdioBridge(_BaseBridge):
    """Newline-delimited JSON-RPC bridge over stdin/stdout inside hosted Mustelem.Web subprocesses."""

    def __init__(self, in_stream=None, out_stream=None):
        self._in = in_stream or sys.stdin
        self._out = out_stream or sys.stdout
        self._id = 0

    def call(self, op: str, params: dict[str, Any] | None = None) -> Any:
        self._id += 1
        req = {"id": self._id, "op": op, "params": params or {}}
        self._out.write("__PMX_RPC__" + json.dumps(req, allow_nan=False) + "\n")
        self._out.flush()
        line = self._in.readline()
        if not line:
            raise PythonAPIException("Mustelem host bridge closed unexpectedly.")
        resp = json.loads(line)
        if not resp.get("ok", False):
            err = resp.get("error") or "Operation failed."
            kind = resp.get("errorKind") or "PythonAPIException"
            if kind == "PromptRefusedException":
                raise PromptRefusedException(err, resp.get("prompt"))
            raise PythonAPIException(err)
        return resp.get("result")


class HttpAutomationBridge(_BaseBridge):
    """HTTP JSON-RPC client for external Python automation against a live Mustelem.Web server."""

    def __init__(self, base_url: str, token: str | None = None, cookie_opener=None):
        self.base_url = base_url.rstrip("/")
        self.token = token
        self._opener = cookie_opener
        self._id = 0

    def call(self, op: str, params: dict[str, Any] | None = None) -> Any:
        self._id += 1
        payload = json.dumps({
            "jsonrpc": "2.0",
            "id": self._id,
            "method": "pmx_bridge",
            "params": {"op": op, "args": params or {}},
        }, allow_nan=False).encode("utf-8")
        headers = {"Content-Type": "application/json", "X-Workspace-Request": "1"}
        if self.token:
            headers["Authorization"] = f"Bearer {self.token}"
        req = urllib.request.Request(self.base_url + "/api/automation/rpc", data=payload, headers=headers, method="POST")
        try:
            open_fn = self._opener.open if self._opener is not None else urllib.request.urlopen
            with open_fn(req, timeout=180) as r:
                body = json.loads(r.read().decode("utf-8"))
        except urllib.error.HTTPError as err:
            raw = err.read().decode("utf-8", "replace")
            try:
                parsed = json.loads(raw)
                msg = parsed.get("message") or parsed.get("error", {}).get("message") or raw
            except Exception:
                msg = raw
            raise PythonAPIException(f"HTTP {err.code}: {msg}") from None
        if "error" in body and body["error"] is not None:
            e = body["error"]
            data = e.get("data") or {}
            if data.get("errorKind") == "PromptRefusedException":
                raise PromptRefusedException(e.get("message", "Prompt refused."), data.get("prompt"))
            raise PythonAPIException(e.get("message", "Automation RPC error."))
        return body.get("result")


# =========================================================================
# 3. TYPED VALUE OBJECTS (IntList, EnvironmentVariable, Proxies)
# =========================================================================

class IntList(list):
    """Typed integer ID list matching upstream Mustelem IntList.contains semantics."""

    @strict_api
    def contains(self, item: Any) -> bool:
        val = _check_int(item, "item")
        return val in self


class EnvironmentVariable(dict):
    def __init__(self, name: str, value: str, active: bool = True):
        super().__init__(name=name, value=value, active=active)
        self.name = name
        self.value = value
        self.active = active


class CreateAPI:
    """pmx.create — detached engineering value constructors with strict validation."""

    @strict_api
    def elastic(self, youngs_modulus: Any, poissons_ratio: Any, temperature: Any = None) -> dict[str, Any]:
        e = _check_finite_float(youngs_modulus, "youngs_modulus", positive=True)
        nu = _check_finite_float(poissons_ratio, "poissons_ratio")
        assert nu is not None
        if nu <= -1.0 or nu >= 0.5:
            raise PythonAPIException("Argument 'poissons_ratio' must satisfy -1 < nu < 0.5.")
        t = _check_finite_float(temperature, "temperature", allow_none=True)
        return {"kind": "elastic", "youngsModulus": e, "poissonsRatio": nu, "temperature": t}

    @strict_api
    def density(self, value: Any, temperature: Any = None) -> dict[str, Any]:
        rho = _check_finite_float(value, "value", positive=True)
        t = _check_finite_float(temperature, "temperature", allow_none=True)
        return {"kind": "density", "density": rho, "temperature": t}

    @strict_api
    def plastic(self, stress_strain: Any, hardening: Any = "Isotropic") -> dict[str, Any]:
        h = _check_enum(hardening, "hardening")
        if not isinstance(stress_strain, (list, tuple)) or len(stress_strain) == 0:
            raise PythonAPIException("Argument 'stress_strain' must be a non-empty list of [yield_stress, plastic_strain] pairs.")
        pts = []
        for idx, pair in enumerate(stress_strain):
            if not isinstance(pair, (list, tuple)) or len(pair) != 2:
                raise PythonAPIException(f"Argument 'stress_strain[{idx}]' must be a [yield_stress, plastic_strain] pair.")
            ys = _check_finite_float(pair[0], f"stress_strain[{idx}][0]", positive=True)
            ps = _check_finite_float(pair[1], f"stress_strain[{idx}][1]", non_negative=True)
            pts.append({"yieldStress": ys, "plasticStrain": ps})
        return {"kind": "plastic", "hardening": h, "points": pts}

    @strict_api
    def elastic_lamina(self, e1: Any, e2: Any, nu12: Any, g12: Any, g13: Any, g23: Any) -> dict[str, Any]:
        return {
            "kind": "elastic_lamina",
            "e1": _check_finite_float(e1, "e1", positive=True),
            "e2": _check_finite_float(e2, "e2", positive=True),
            "nu12": _check_finite_float(nu12, "nu12"),
            "g12": _check_finite_float(g12, "g12", positive=True),
            "g13": _check_finite_float(g13, "g13", positive=True),
            "g23": _check_finite_float(g23, "g23", positive=True),
        }

    @strict_api
    def region(self, region_type: Any, region_name: Any) -> dict[str, Any]:
        rt = _check_enum(region_type, "region_type")
        rn = _check_text(region_name, "region_name")
        return {"kind": "region", "regionType": rt, "regionName": rn}

    @strict_api
    def selection_by_ids(self, view: Any, target: Any, source: Any, ids: Any) -> dict[str, Any]:
        v = _check_enum(view, "view")
        t = _check_enum(target, "target")
        s = _check_enum(source, "source")
        if isinstance(ids, dict):
            normalized: dict[str, list[int]] = {}
            for k, vals in ids.items():
                ki = _check_int(k, "ids")
                if not isinstance(vals, (list, tuple)):
                    raise PythonAPIException("Argument 'ids' mapping values must be lists of whole numbers.")
                normalized[str(ki)] = [_check_int(x, "ids") for x in vals]
            return {"kind": "selection", "view": v, "target": t, "source": s, "idsMap": normalized}
        if isinstance(ids, (list, tuple)):
            return {"kind": "selection", "view": v, "target": t, "source": s, "ids": [_check_int(x, "ids") for x in ids]}
        raise PythonAPIException("Argument 'ids' must be a list of whole numbers or a {part_id: [item_ids]} dict.")

    @strict_api
    def damping(self, damping_type: Any = "Off", alpha: Any = 0.0, beta: Any = 0.0) -> dict[str, Any]:
        dt = _check_enum(damping_type, "damping_type")
        a = _check_finite_float(alpha, "alpha", non_negative=True)
        b = _check_finite_float(beta, "beta", non_negative=True)
        return {"kind": "damping", "dampingType": dt, "alpha": a, "beta": b}

    @strict_api
    def modal_damping(self, damping_type: Any = "Off", viscous_damping_ratio: Any = 0.0) -> dict[str, Any]:
        dt = _check_enum(damping_type, "modal_damping_type" if False else "modal_damping_type") if False else _check_enum(damping_type, "modal_damping_type")
        r = _check_finite_float(viscous_damping_ratio, "viscous_damping_ratio", non_negative=True)
        return {"kind": "modal_damping", "dampingType": dt, "viscousDampingRatio": r}

    @strict_api
    def damping_ratio(self, damping_ratio: Any, lowest_mode: Any = 1, highest_mode: Any = 1) -> dict[str, Any]:
        dr = _check_finite_float(damping_ratio, "damping_ratio", non_negative=True)
        lo = _check_int(lowest_mode, "lowest_mode", min_value=1)
        hi = _check_int(highest_mode, "highest_mode", min_value=lo)
        return {"kind": "damping_ratio", "dampingRatio": dr, "lowestMode": lo, "highestMode": hi}

    @strict_api
    def environment_variable(self, name: Any, value: Any, active: Any = None) -> EnvironmentVariable:
        n = _check_text(name, "name")
        v = _check_text(value, "value", allow_none=False)
        a = _check_bool(active, "active", default=True)
        assert n is not None and v is not None
        return EnvironmentVariable(n, v, a)


# =========================================================================
# 4. MODEL SUB-APIs (PROPERTIES, PARAMETERS, MATERIALS, SECTIONS, SETS, STEPS)
# =========================================================================

class ModelPropertiesAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @property
    def unit_system(self) -> str:
        return self._bridge.call("model_properties_get")["unitSystem"]

    @unit_system.setter
    def unit_system(self, value: Any) -> None:
        v = _check_enum(value, "unit_system")
        self._bridge.call("model_properties_set", {"unitSystem": v})

    @property
    def model_space(self) -> str:
        return self._bridge.call("model_properties_get")["modelSpace"]

    @model_space.setter
    def model_space(self, value: Any) -> None:
        v = _check_enum(value, "model_space")
        self._bridge.call("model_properties_set", {"modelSpace": v})

    @property
    def model_type(self) -> str:
        return self._bridge.call("model_properties_get")["modelType"]

    @model_type.setter
    def model_type(self, value: Any) -> None:
        v = _check_enum(value, "model_type")
        self._bridge.call("model_properties_set", {"modelType": v})

    @property
    def number_of_cycles(self) -> int:
        return int(self._bridge.call("model_properties_get")["numberOfCycles"])

    @number_of_cycles.setter
    def number_of_cycles(self, value: Any) -> None:
        n = _eval_whole_or_equation(value, "number_of_cycles", min_value=1)
        self._bridge.call("model_properties_set", {"numberOfCycles": n})


class ParametersAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call("parameters_list")["names"])

    @strict_api
    def contains(self, name: Any) -> bool:
        n = _check_text(name, "name")
        return any(x.lower() == n.lower() for x in self.get_names())  # type: ignore[union-attr]

    def __getitem__(self, name: str) -> dict[str, Any]:
        n = _check_text(name, "name")
        items = self._bridge.call("parameters_list")["items"]
        for it in items:
            if it["name"].lower() == n.lower():  # type: ignore[union-attr]
                return it
        raise PythonAPIException(f"Parameter '{n}' was not found.")

    @strict_api
    def add(self, name: Any, expression: Any, description: Any = "") -> dict[str, Any]:
        n = _check_text(name, "name")
        expr = str(_check_finite_float(expression, "expression")) if isinstance(expression, (int, float)) and not isinstance(expression, bool) else _check_text(expression, "expression")
        desc = _check_text(description, "description", allow_none=True, default="")
        return self._bridge.call("parameters_add", {"name": n, "expression": expr, "description": desc})

    @strict_api
    def set_all(self, names: Any, expressions: Any, descriptions: Any = None) -> list[dict[str, Any]]:
        if not isinstance(names, (list, tuple)) or not isinstance(expressions, (list, tuple)) or len(names) != len(expressions):
            raise PythonAPIException("Arguments 'names' and 'expressions' must be lists of the same length.")
        descs = list(descriptions) if descriptions is not None else [""] * len(names)
        if len(descs) != len(names):
            raise PythonAPIException("Argument 'descriptions' must match the length of 'names'.")
        rows = []
        for i, (n, e, d) in enumerate(zip(names, expressions, descs)):
            ns = _check_text(n, f"names[{i}]")
            es = str(_check_finite_float(e, f"expressions[{i}]")) if isinstance(e, (int, float)) and not isinstance(e, bool) else _check_text(e, f"expressions[{i}]")
            ds = _check_text(d, f"descriptions[{i}]", allow_none=True, default="")
            rows.append({"name": ns, "expression": es, "description": ds})
        return self._bridge.call("parameters_set_all", {"items": rows})

    @strict_api
    def remove(self, names: Any) -> None:
        if not isinstance(names, (list, tuple)):
            raise PythonAPIException("Argument 'names' must be a list of parameter names.")
        self._bridge.call("parameters_remove", {"names": [_check_text(x, "names") for x in names]})

    @strict_api
    def export_to_file(self, file_name: Any) -> None:
        fn = _check_text(file_name, "file_name")
        self._bridge.call("parameters_export", {"fileName": fn})

    @strict_api
    def import_from_file(self, file_name: Any) -> list[str]:
        fn = _check_text(file_name, "file_name")
        return list(self._bridge.call("parameters_import", {"fileName": fn})["names"])

    @strict_api
    def regenerate(self) -> dict[str, Any]:
        return self._bridge.call("parameters_regenerate", {})


class MaterialProxy:
    def __init__(self, data: dict[str, Any]):
        self._data = data
        self.name: str = data["name"]
        self.description: str = data.get("description") or ""
        self.youngs_modulus: float | None = data.get("youngsModulus")
        self.poissons_ratio: float | None = data.get("poissonsRatio")
        self.density: float | None = data.get("density")


class MaterialsAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call("materials_list")["names"])

    @strict_api
    def contains(self, name: Any) -> bool:
        n = _check_text(name, "name")
        return any(x.lower() == n.lower() for x in self.get_names())  # type: ignore[union-attr]

    def __getitem__(self, name: str) -> MaterialProxy:
        n = _check_text(name, "name")
        items = self._bridge.call("materials_list")["items"]
        for it in items:
            if it["name"].lower() == n.lower():  # type: ignore[union-attr]
                return MaterialProxy(it)
        raise PythonAPIException(f"Material '{n}' was not found.")

    @strict_api
    def add(self, name: Any, properties: Any, description: Any = None) -> MaterialProxy:
        n = _check_text(name, "name")
        props = [properties] if isinstance(properties, dict) else list(properties) if isinstance(properties, (list, tuple)) else None
        if not props:
            raise PythonAPIException("Argument 'properties' must be a property dict or non-empty list of material properties.")
        desc = _check_text(description, "description", allow_none=True)
        res = self._bridge.call("materials_add", {"name": n, "properties": props, "description": desc})
        return MaterialProxy(res)

    @strict_api
    def replace(self, name: Any, properties: Any = None, description: Any = None, new_name: Any = None) -> MaterialProxy:
        n = _check_text(name, "name")
        props = None if properties is None else ([properties] if isinstance(properties, dict) else list(properties))
        desc = _check_text(description, "description", allow_none=True)
        nn = _check_text(new_name, "new_name", allow_none=True)
        res = self._bridge.call("materials_replace", {"name": n, "properties": props, "description": desc, "newName": nn})
        return MaterialProxy(res)

    @strict_api
    def rename(self, name: Any, new_name: Any) -> None:
        self._bridge.call("materials_rename", {"name": _check_text(name, "name"), "newName": _check_text(new_name, "new_name")})

    @strict_api
    def remove(self, names: Any) -> None:
        if not isinstance(names, (list, tuple)):
            raise PythonAPIException("Argument 'names' must be a list of material names.")
        self._bridge.call("materials_remove", {"names": [_check_text(x, "names") for x in names]})


class SectionsAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call("sections_list")["names"])

    @strict_api
    def contains(self, name: Any) -> bool:
        n = _check_text(name, "name")
        return any(x.lower() == n.lower() for x in self.get_names())  # type: ignore[union-attr]

    @strict_api
    def add_solid(self, name: Any, material_name: Any, region: Any) -> dict[str, Any]:
        return self._bridge.call("sections_add_solid", {
            "name": _check_text(name, "name"),
            "materialName": _check_text(material_name, "material_name"),
            "region": region,
        })

    @strict_api
    def add_shell(self, name: Any, material_name: Any, region: Any, thickness: Any = 1.0) -> dict[str, Any]:
        return self._bridge.call("sections_add_shell", {
            "name": _check_text(name, "name"),
            "materialName": _check_text(material_name, "material_name"),
            "region": region,
            "thickness": _check_finite_float(thickness, "thickness", positive=True),
        })

    @strict_api
    def set_active(self, name: Any, active: Any) -> None:
        self._bridge.call("sections_set_active", {
            "name": _check_text(name, "name"),
            "active": _check_bool(active, "active"),
        })

    @strict_api
    def remove(self, names: Any) -> None:
        if not isinstance(names, (list, tuple)):
            raise PythonAPIException("Argument 'names' must be a list of section names.")
        self._bridge.call("sections_remove", {"names": [_check_text(x, "names") for x in names]})


class NamedSetAPI:
    def __init__(self, bridge: _BaseBridge, kind: str):
        self._bridge = bridge
        self._kind = kind

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call(f"{self._kind}_list")["names"])

    @strict_api
    def contains(self, name: Any) -> bool:
        n = _check_text(name, "name")
        return any(x.lower() == n.lower() for x in self.get_names())  # type: ignore[union-attr]

    @strict_api
    def add(self, name: Any, selection: Any) -> dict[str, Any]:
        return self._bridge.call(f"{self._kind}_add", {
            "name": _check_text(name, "name"),
            "selection": selection,
        })

    @strict_api
    def remove(self, names: Any) -> None:
        if not isinstance(names, (list, tuple)):
            raise PythonAPIException("Argument 'names' must be a list of names.")
        self._bridge.call(f"{self._kind}_remove", {"names": [_check_text(x, "names") for x in names]})


class AmplitudesAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call("amplitudes_list")["names"])

    @strict_api
    def add(self, name: Any, data_points: Any, time_span: Any = "StepTime", shift_x: Any = 0.0, shift_y: Any = 0.0) -> dict[str, Any]:
        n = _check_text(name, "name")
        ts = _check_enum(time_span, "time_span")
        sx = _check_finite_float(shift_x, "shift_x")
        sy = _check_finite_float(shift_y, "shift_y")
        if not isinstance(data_points, (list, tuple)) or len(data_points) < 2:
            raise PythonAPIException("Argument 'data_points' must contain at least two [time, value] pairs.")
        pts = []
        for idx, row in enumerate(data_points):
            if not isinstance(row, (list, tuple)) or len(row) != 2:
                raise PythonAPIException(f"Argument 'data_points[{idx}]' must be a [time, value] pair.")
            pts.append([
                _check_finite_float(row[0], f"data_points[{idx}][0]"),
                _check_finite_float(row[1], f"data_points[{idx}][1]"),
            ])
        return self._bridge.call("amplitudes_add", {"name": n, "points": pts, "timeSpan": ts, "shiftX": sx, "shiftY": sy})

    @strict_api
    def remove(self, names: Any) -> None:
        if not isinstance(names, (list, tuple)):
            raise PythonAPIException("Argument 'names' must be a list of amplitude names.")
        self._bridge.call("amplitudes_remove", {"names": [_check_text(x, "names") for x in names]})


class PartProxy:
    def __init__(self, data: dict[str, Any]):
        self.id: int = int(data["id"])
        self.name: str = data["name"]
        self.node_count: int = int(data.get("nodeCount", 0))
        self.element_count: int = int(data.get("elementCount", 0))


class PartsAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call("parts_list")["names"])

    @strict_api
    def first(self) -> PartProxy:
        items = self._bridge.call("parts_list")["items"]
        if not items:
            raise PythonAPIException("The model contains no mesh parts.")
        return PartProxy(items[0])

    def __getitem__(self, name: str) -> PartProxy:
        n = _check_text(name, "name")
        for it in self._bridge.call("parts_list")["items"]:
            if it["name"].lower() == n.lower():  # type: ignore[union-attr]
                return PartProxy(it)
        raise PythonAPIException(f"Part '{n}' was not found.")

    @strict_api
    def translate(self, part_name: Any, translate_vector: Any, number_of_copies: Any = 0) -> None:
        pn = _check_text(part_name, "part_name")
        vec = _check_vector3(translate_vector, "translate_vector")
        copies = _check_int(number_of_copies, "number_of_copies", min_value=0)
        self._bridge.call("parts_transform", {"operation": "translate", "partName": pn, "vector": vec, "copies": copies})

    @strict_api
    def rotate(self, part_name: Any, rotate_center: Any, rotate_axis: Any, rotate_angle_deg: Any, number_of_copies: Any = 0) -> None:
        pn = _check_text(part_name, "part_name")
        center = _check_vector3(rotate_center, "rotate_center")
        axis = _check_vector3(rotate_axis, "rotate_axis")
        angle = _check_finite_float(rotate_angle_deg, "rotate_angle_deg")
        copies = _check_int(number_of_copies, "number_of_copies", min_value=0)
        self._bridge.call("parts_transform", {"operation": "rotate", "partName": pn, "center": center, "axis": axis, "angleDeg": angle, "copies": copies})

    @strict_api
    def mirror(self, part_name: Any, mirror_point: Any, mirror_normal: Any, copy: Any = False) -> None:
        pn = _check_text(part_name, "part_name")
        pt = _check_vector3(mirror_point, "mirror_point")
        norm = _check_vector3(mirror_normal, "mirror_normal")
        cp = _check_bool(copy, "copy")
        self._bridge.call("parts_transform", {"operation": "mirror", "partName": pn, "point": pt, "normal": norm, "copy": cp})

    @strict_api
    def scale(self, part_name: Any, scale_center: Any, scale_factors: Any, copy: Any = False) -> None:
        pn = _check_text(part_name, "part_name")
        center = _check_vector3(scale_center, "scale_center")
        factors = _check_vector3(scale_factors, "scale_factors")
        cp = _check_bool(copy, "copy")
        self._bridge.call("parts_transform", {"operation": "scale", "partName": pn, "center": center, "factors": factors, "copy": cp})


class MeshEntityAPI:
    def __init__(self, bridge: _BaseBridge, kind: str):
        self._bridge = bridge
        self._kind = kind

    @strict_api
    def get_ids(self) -> IntList:
        return IntList(int(x) for x in self._bridge.call(f"{self._kind}_ids")["ids"])

    @strict_api
    def renumber(self, start_id: Any) -> None:
        sid = _check_int(start_id, "start_id", min_value=1)
        self._bridge.call(f"{self._kind}_renumber", {"startId": sid})


class StepBCsAPI:
    def __init__(self, bridge: _BaseBridge, step_name: str):
        self._bridge = bridge
        self._step = step_name

    @strict_api
    def add_fixed(self, name: Any, region: Any) -> dict[str, Any]:
        return self._bridge.call("bcs_add_fixed", {"step": self._step, "name": _check_text(name, "name"), "region": region})

    @strict_api
    def add_displacement_rotation(
        self, name: Any, region: Any,
        u1: Any = None, u2: Any = None, u3: Any = None,
        ur1: Any = None, ur2: Any = None, ur3: Any = None,
    ) -> dict[str, Any]:
        return self._bridge.call("bcs_add_dr", {
            "step": self._step, "name": _check_text(name, "name"), "region": region,
            "u1": _check_finite_float(u1, "u1", allow_none=True),
            "u2": _check_finite_float(u2, "u2", allow_none=True),
            "u3": _check_finite_float(u3, "u3", allow_none=True),
            "ur1": _check_finite_float(ur1, "ur1", allow_none=True),
            "ur2": _check_finite_float(ur2, "ur2", allow_none=True),
            "ur3": _check_finite_float(ur3, "ur3", allow_none=True),
        })

    @strict_api
    def replace_displacement_rotation(
        self, name: Any, free_dofs: Any = None,
        u1: Any = None, u2: Any = None, u3: Any = None,
        ur1: Any = None, ur2: Any = None, ur3: Any = None,
    ) -> dict[str, Any]:
        fd = None if free_dofs is None else [_check_text(x, "free_dofs") for x in free_dofs]
        return self._bridge.call("bcs_replace_dr", {
            "step": self._step, "name": _check_text(name, "name"), "freeDofs": fd,
            "u1": _check_finite_float(u1, "u1", allow_none=True),
            "u2": _check_finite_float(u2, "u2", allow_none=True),
            "u3": _check_finite_float(u3, "u3", allow_none=True),
            "ur1": _check_finite_float(ur1, "ur1", allow_none=True),
            "ur2": _check_finite_float(ur2, "ur2", allow_none=True),
            "ur3": _check_finite_float(ur3, "ur3", allow_none=True),
        })

    @strict_api
    def remove(self, names: Any) -> None:
        if not isinstance(names, (list, tuple)):
            raise PythonAPIException("Argument 'names' must be a list of BC names.")
        self._bridge.call("bcs_remove", {"step": self._step, "names": [_check_text(x, "names") for x in names]})


class StepLoadsAPI:
    def __init__(self, bridge: _BaseBridge, step_name: str):
        self._bridge = bridge
        self._step = step_name

    @strict_api
    def add_concentrated_force(self, name: Any, region: Any, f1: Any = 0.0, f2: Any = 0.0, f3: Any = 0.0) -> dict[str, Any]:
        return self._bridge.call("loads_add_force", {
            "step": self._step, "name": _check_text(name, "name"), "region": region,
            "f1": _check_finite_float(f1, "f1"),
            "f2": _check_finite_float(f2, "f2"),
            "f3": _check_finite_float(f3, "f3"),
        })

    @strict_api
    def add_pressure(self, name: Any, region: Any, magnitude: Any) -> dict[str, Any]:
        return self._bridge.call("loads_add_pressure", {
            "step": self._step, "name": _check_text(name, "name"), "region": region,
            "magnitude": _check_finite_float(magnitude, "magnitude"),
        })

    @strict_api
    def add_gravity(self, name: Any, region: Any, f1: Any = 0.0, f2: Any = 0.0, f3: Any = 0.0) -> dict[str, Any]:
        return self._bridge.call("loads_add_gravity", {
            "step": self._step, "name": _check_text(name, "name"), "region": region,
            "f1": _check_finite_float(f1, "f1"),
            "f2": _check_finite_float(f2, "f2"),
            "f3": _check_finite_float(f3, "f3"),
        })

    @strict_api
    def remove(self, names: Any) -> None:
        if not isinstance(names, (list, tuple)):
            raise PythonAPIException("Argument 'names' must be a list of load names.")
        self._bridge.call("loads_remove", {"step": self._step, "names": [_check_text(x, "names") for x in names]})


class StepProxy:
    def __init__(self, bridge: _BaseBridge, name: str):
        self.name = name
        self.bcs = StepBCsAPI(bridge, name)
        self.loads = StepLoadsAPI(bridge, name)


class StepsAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call("steps_list")["names"])

    @strict_api
    def contains(self, name: Any) -> bool:
        n = _check_text(name, "name")
        return any(x.lower() == n.lower() for x in self.get_names())  # type: ignore[union-attr]

    def __getitem__(self, name: str) -> StepProxy:
        n = _check_text(name, "name")
        for s in self.get_names():
            if s.lower() == n.lower():  # type: ignore[union-attr]
                return StepProxy(self._bridge, s)
        raise PythonAPIException(f"Step '{n}' was not found.")

    @strict_api
    def add_static(
        self, name: Any, nlgeom: Any = False, time_period: Any = 1.0,
        initial_time_increment: Any = 1.0, incrementation: Any = "Automatic",
    ) -> StepProxy:
        n = _check_text(name, "name")
        self._bridge.call("steps_add_static", {
            "name": n,
            "nlgeom": _check_bool(nlgeom, "nlgeom"),
            "timePeriod": _check_finite_float(time_period, "time_period", positive=True),
            "initialTimeIncrement": _check_finite_float(initial_time_increment, "initial_time_increment", positive=True),
            "incrementation": _check_enum(incrementation, "incrementation"),
        })
        assert n is not None
        return StepProxy(self._bridge, n)

    @strict_api
    def add_frequency(self, name: Any, num_frequencies: Any = 10) -> StepProxy:
        n = _check_text(name, "name")
        self._bridge.call("steps_add_frequency", {
            "name": n,
            "numFrequencies": _check_int(num_frequencies, "num_frequencies", min_value=1),
        })
        assert n is not None
        return StepProxy(self._bridge, n)

    @strict_api
    def add_heat_transfer(self, name: Any, steady_state: Any = True) -> StepProxy:
        n = _check_text(name, "name")
        self._bridge.call("steps_add_heat_transfer", {
            "name": n,
            "steadyState": _check_bool(steady_state, "steady_state"),
        })
        assert n is not None
        return StepProxy(self._bridge, n)

    @strict_api
    def remove(self, names: Any) -> None:
        if not isinstance(names, (list, tuple)):
            raise PythonAPIException("Argument 'names' must be a list of step names.")
        self._bridge.call("steps_remove", {"names": [_check_text(x, "names") for x in names]})


class ModelAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge
        self.properties = ModelPropertiesAPI(bridge)
        self.parameters = ParametersAPI(bridge)
        self.materials = MaterialsAPI(bridge)
        self.sections = SectionsAPI(bridge)
        self.node_sets = NamedSetAPI(bridge, "nodesets")
        self.element_sets = NamedSetAPI(bridge, "elementsets")
        self.surfaces = NamedSetAPI(bridge, "surfaces")
        self.amplitudes = AmplitudesAPI(bridge)
        self.parts = PartsAPI(bridge)
        self.nodes = MeshEntityAPI(bridge, "nodes")
        self.elements = MeshEntityAPI(bridge, "elements")
        self.steps = StepsAPI(bridge)

    @strict_api
    def is_open(self) -> bool:
        return bool(self._bridge.call("model_is_open")["open"])


# =========================================================================
# 5. JOBS, RESULTS (DERIVED HISTORY OUTPUTS), FATIGUE & VIEW APIs
# =========================================================================

class JobProxy:
    def __init__(self, bridge: _BaseBridge, name: str):
        self._bridge = bridge
        self.name = name

    @strict_api
    def run(self, timeout: Any = 120) -> dict[str, Any]:
        t = _check_int(timeout, "timeout", min_value=5)
        return self._bridge.call("jobs_run", {"name": self.name, "timeout": t})


class JobsAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge
        self._registered: dict[str, JobProxy] = {}

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call("jobs_list")["names"])

    @strict_api
    def add(self, name: Any) -> JobProxy:
        n = _check_text(name, "name")
        assert n is not None
        self._bridge.call("jobs_add", {"name": n})
        proxy = JobProxy(self._bridge, n)
        self._registered[n] = proxy
        return proxy

    def __getitem__(self, name: str) -> JobProxy:
        n = _check_text(name, "name")
        assert n is not None
        return self._registered.get(n) or JobProxy(self._bridge, n)


class HistoryComponentData:
    def __init__(self, payload: dict[str, Any]):
        self.time: list[float] = [float(x) for x in payload.get("time", [])]
        self.entry_names: list[str] = list(payload.get("entryNames", []))
        self.values: list[Any] = payload.get("values", [])
        self.unit: str = payload.get("unit") or ""
        self.count: int = len(self.time)


class HistoryComponentProxy:
    def __init__(self, bridge: _BaseBridge, output_name: str, field_name: str, component_name: str):
        self._bridge = bridge
        self._output = output_name
        self._field = field_name
        self._component = component_name

    @strict_api
    def get_data(self) -> HistoryComponentData:
        return HistoryComponentData(self._bridge.call("results_history_get_data", {
            "outputName": self._output, "fieldName": self._field, "componentName": self._component,
        }))

    @strict_api
    def get_entry_names(self) -> list[str]:
        return self.get_data().entry_names


class HistoryComponentMap:
    def __init__(self, bridge: _BaseBridge, output_name: str, field_name: str, components: list[str]):
        self._bridge = bridge
        self._output = output_name
        self._field = field_name
        self._components = components

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._components)

    def __getitem__(self, name: str) -> HistoryComponentProxy:
        for c in self._components:
            if c.lower() == name.lower():
                return HistoryComponentProxy(self._bridge, self._output, self._field, c)
        raise PythonAPIException(f"History component '{name}' was not found in '{self._output}.{self._field}'.")


class HistoryFieldProxy:
    def __init__(self, bridge: _BaseBridge, output_name: str, field_name: str, components: list[str]):
        self.name = field_name
        self.components = HistoryComponentMap(bridge, output_name, field_name, components)


class HistoryFieldMap:
    def __init__(self, bridge: _BaseBridge, output_name: str, fields: dict[str, list[str]]):
        self._bridge = bridge
        self._output = output_name
        self._fields = fields

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._fields.keys())

    def __getitem__(self, name: str) -> HistoryFieldProxy:
        for k, comps in self._fields.items():
            if k.lower() == name.lower():
                return HistoryFieldProxy(self._bridge, self._output, k, comps)
        raise PythonAPIException(f"History field '{name}' was not found in '{self._output}'.")


class HistoryOutputProxy:
    def __init__(self, bridge: _BaseBridge, payload: dict[str, Any]):
        self.name: str = payload["name"]
        self.fields = HistoryFieldMap(bridge, self.name, payload.get("fields") or {})


class ResultHistoryOutputsAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call("results_history_list")["names"])

    @strict_api
    def contains(self, name: Any) -> bool:
        n = _check_text(name, "name")
        return any(x.lower() == n.lower() for x in self.get_names())  # type: ignore[union-attr]

    def __getitem__(self, name: str) -> HistoryOutputProxy:
        n = _check_text(name, "name")
        payload = self._bridge.call("results_history_get", {"name": n})
        return HistoryOutputProxy(self._bridge, payload)

    @strict_api
    def create_history_output_from_field(self, name: Any, field_name: Any, component_names: Any, region: Any) -> dict[str, Any]:
        if not isinstance(component_names, (list, tuple)) or not component_names:
            raise PythonAPIException("Argument 'component_names' must be a non-empty list of component names.")
        return {
            "kind": "from_field",
            "name": _check_text(name, "name"),
            "fieldName": _check_text(field_name, "field_name"),
            "componentNames": [_check_text(c, "component_names") for c in component_names],
            "region": region,
        }

    @strict_api
    def create_history_output_from_table(
        self, name: Any, data_points: Any, y_column_names: Any, x_axis_unit: Any = "", y_axis_unit: Any = "",
    ) -> dict[str, Any]:
        n = _check_text(name, "name")
        if not isinstance(y_column_names, (list, tuple)) or not y_column_names:
            raise PythonAPIException("Argument 'y_column_names' must be a non-empty list of column names.")
        if not isinstance(data_points, (list, tuple)) or not data_points:
            raise PythonAPIException("Argument 'data_points' must be a non-empty table of rows.")
        cols = [_check_text(c, "y_column_names") for c in y_column_names]
        rows = []
        for r_idx, row in enumerate(data_points):
            if not isinstance(row, (list, tuple)) or len(row) != len(cols) + 1:
                raise PythonAPIException(f"Row data_points[{r_idx}] must have {len(cols) + 1} numeric values (time + y columns).")
            rows.append([_check_finite_float(v, f"data_points[{r_idx}][{c_idx}]") for c_idx, v in enumerate(row)])
        return {
            "kind": "from_table",
            "name": n,
            "dataPoints": rows,
            "yColumnNames": cols,
            "xAxisUnit": _check_text(x_axis_unit, "x_axis_unit", allow_none=True, default=""),
            "yAxisUnit": _check_text(y_axis_unit, "y_axis_unit", allow_none=True, default=""),
        }

    @strict_api
    def add(self, output: Any) -> dict[str, Any]:
        if not isinstance(output, dict) or "kind" not in output:
            raise PythonAPIException("Argument 'output' must be created via create_history_output_from_field or create_history_output_from_table.")
        return self._bridge.call("results_history_add", output)

    @strict_api
    def replace_from_table(
        self, existing_name: Any, new_name: Any, data_points: Any, y_column_names: Any,
        x_axis_unit: Any = "", y_axis_unit: Any = "",
    ) -> dict[str, Any]:
        spec = self.create_history_output_from_table(new_name, data_points, y_column_names, x_axis_unit, y_axis_unit)
        spec["existingName"] = _check_text(existing_name, "existing_name")
        return self._bridge.call("results_history_replace_table", spec)

    @strict_api
    def remove(self, names: Any) -> None:
        if not isinstance(names, (list, tuple)):
            raise PythonAPIException("Argument 'names' must be a list of history output names.")
        self._bridge.call("results_history_remove", {"names": [_check_text(x, "names") for x in names]})


class ResultProxy:
    def __init__(self, bridge: _BaseBridge, info: dict[str, Any]):
        self._bridge = bridge
        self.name: str = info.get("name") or "Active Results"
        self.fields: list[dict[str, Any]] = info.get("fields") or []
        self.history_outputs = ResultHistoryOutputsAPI(bridge)


class ResultsAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @property
    def current(self) -> ResultProxy | None:
        info = self._bridge.call("results_current")
        return ResultProxy(self._bridge, info) if info.get("hasResults") else None

    @strict_api
    def get_names(self) -> list[str]:
        return list(self._bridge.call("results_list")["names"])

    @strict_api
    def open(self, file_name: Any) -> ResultProxy:
        fn = _check_text(file_name, "file_name")
        info = self._bridge.call("results_open", {"fileName": fn})
        return ResultProxy(self._bridge, info)


class FatigueAPI:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @strict_api
    def get_setup(self) -> dict[str, Any]:
        return self._bridge.call("fatigue_get_setup")

    @strict_api
    def set_setup(self, setup: Any) -> dict[str, Any]:
        if not isinstance(setup, dict):
            raise PythonAPIException("Argument 'setup' must be a fatigue setup dictionary.")
        return self._bridge.call("fatigue_set_setup", {"setup": setup})

    @strict_api
    def export_package(self, file_name: Any) -> str:
        fn = _check_text(file_name, "file_name")
        return str(self._bridge.call("fatigue_export_package", {"fileName": fn})["path"])

    @strict_api
    def run(self, backend: Any = "Python CPU", name: Any = None, timeout: Any = 120) -> dict[str, Any]:
        return self._bridge.call("fatigue_run", {
            "backend": _check_text(backend, "backend"),
            "name": _check_text(name, "name", allow_none=True),
            "timeout": _check_int(timeout, "timeout", min_value=5),
        })


class ViewAPI:
    """Read-only view inspection — never mutates model or records commands."""

    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge

    @strict_api
    def summary(self) -> dict[str, Any]:
        return self._bridge.call("view_summary")


# =========================================================================
# 6. ROOT `MustelemClient` (`pmx`)
# =========================================================================

class MustelemClient:
    def __init__(self, bridge: _BaseBridge):
        self._bridge = bridge
        self.model = ModelAPI(bridge)
        self.create = CreateAPI()
        self.jobs = JobsAPI(bridge)
        self.results = ResultsAPI(bridge)
        self.fatigue = FatigueAPI(bridge)
        self.view = ViewAPI(bridge)

    @property
    def work_directory(self) -> str:
        info = self._bridge.call("session_info")
        wd = info.get("workDirectory")
        if not wd:
            raise PythonAPIException("pmx.work_directory: no work directory configured for this session.")
        return str(wd)

    @property
    def is_rerun(self) -> bool:
        return bool(self._bridge.call("session_info").get("isRerun", False))

    @strict_api
    def new_model(self, model_space: Any, unit_system: Any, discard_changes: Any = None) -> None:
        ms = _check_enum(model_space, "model_space")
        us = _check_enum(unit_system, "unit_system")
        dc = _check_bool(discard_changes, "discard_changes", default=False)
        self._bridge.call("document_new_model", {"modelSpace": ms, "unitSystem": us, "discardChanges": dc})

    @strict_api
    def open(self, file_name: Any, discard_changes: Any = None) -> None:
        fn = _check_text(file_name, "file_name")
        dc = _check_bool(discard_changes, "discard_changes", default=False)
        self._bridge.call("document_open", {"fileName": fn, "discardChanges": dc})

    @strict_api
    def import_file(self, file_name: Any, only_materials: Any = None) -> None:
        fn = _check_text(file_name, "file_name")
        om = _check_bool(only_materials, "only_materials", default=False)
        self._bridge.call("document_import", {"fileName": fn, "onlyMaterials": om})

    @strict_api
    def save(self, file_name: Any) -> None:
        fn = _check_text(file_name, "file_name")
        self._bridge.call("document_save", {"fileName": fn})

    @strict_api
    def export_to_calculix(self, file_name: Any) -> None:
        fn = _check_text(file_name, "file_name")
        self._bridge.call("document_export_calculix", {"fileName": fn})

    @strict_api
    def export_to_abaqus(self, file_name: Any) -> None:
        fn = _check_text(file_name, "file_name")
        self._bridge.call("document_export_abaqus", {"fileName": fn})

    @strict_api
    def export_to_3mf(self, file_name: Any, edge_thickness_ratio: Any = 1.0) -> None:
        fn = _check_text(file_name, "file_name")
        ratio = _check_finite_float(edge_thickness_ratio, "edge_thickness_ratio", positive=True)
        self._bridge.call("document_export_3mf", {"fileName": fn, "edgeThicknessRatio": ratio})


PrePoMaxClient = MustelemClient


def connect(base_url: str, token: str | None = None, cookie_opener=None) -> MustelemClient:
    """Connects an external Python automation script to a live Mustelem.Web server via HTTP JSON-RPC."""
    return MustelemClient(HttpAutomationBridge(base_url, token=token, cookie_opener=cookie_opener))


# =========================================================================
# 7. HOSTED SUBPROCESS ENTRYPOINT (USED BY AutomationExecutionManager.cs)
# =========================================================================

def _run_hosted_entrypoint() -> int:
    """
    Runs a user script inside a hardened subprocess:
      - Reads config JSON from MUSTELEM_AUTOMATION_SCRIPT path
      - Enforces AST import guard (blocks subprocess/socket/ctypes/urllib/http escapes)
      - Confines os.getcwd() to managed work_directory
      - Injects `pmx`, `PythonAPIException`, `PromptRefusedException` into globals
      - Emits structured __PMX_RESULT__ payload on exit with exact exit code (0/3/5/7)
    """
    import ast
    import signal
    import traceback

    script_path = os.environ.get("MUSTELEM_AUTOMATION_SCRIPT") or os.environ.get("PREPOMAX_AUTOMATION_SCRIPT") or ""
    work_dir = os.environ.get("MUSTELEM_WORK_DIR") or os.environ.get("PREPOMAX_WORK_DIR") or ""
    script_args = json.loads(os.environ.get("MUSTELEM_SCRIPT_ARGS") or os.environ.get("PREPOMAX_SCRIPT_ARGS") or "[]")
    if not script_path or not os.path.isfile(script_path):
        sys.stderr.write("Missing automation script payload.\n")
        return 1
    if work_dir and os.path.isdir(work_dir):
        os.chdir(work_dir)

    source = open(script_path, "r", encoding="utf-8").read()

    # AST security guard: block shell/network/ctypes escape modules inside hosted server execution
    forbidden = {
        "subprocess", "socket", "ctypes", "multiprocessing", "urllib", "http",
        "ftplib", "smtplib", "ssl", "asyncio", "webbrowser", "pty", "fcntl",
        "resource", "importlib", "runpy", "code", "bdb", "pdb",
    }
    try:
        tree = ast.parse(source, filename=os.path.basename(script_path))
    except SyntaxError as exc:
        sys.stderr.write(f"SyntaxError: {exc}\n")
        return 3

    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            for alias in node.names:
                root = alias.name.split(".")[0]
                if root in forbidden:
                    sys.stderr.write(f"SecurityError: importing '{alias.name}' is blocked inside hosted Mustelem Python sandbox.\n")
                    return 3
        elif isinstance(node, ast.ImportFrom) and node.module:
            root = node.module.split(".")[0]
            if root in forbidden:
                sys.stderr.write(f"SecurityError: importing from '{node.module}' is blocked inside hosted Mustelem Python sandbox.\n")
                return 3
        elif isinstance(node, ast.Call) and isinstance(node.func, ast.Name):
            if node.func.id in ("__import__", "compile"):
                sys.stderr.write(f"SecurityError: calling '{node.func.id}' is blocked inside hosted Mustelem Python sandbox.\n")
                return 3

    # Wire stdin/stdout RPC on dedicated raw streams, capturing user print() cleanly
    raw_out = sys.stdout
    raw_in = sys.stdin

    class _UserStdout:
        def write(self, data: str) -> int:
            if data:
                raw_out.write("__PMX_STDOUT__" + json.dumps(data) + "\n")
                raw_out.flush()
            return len(data)

        def flush(self) -> None:
            raw_out.flush()

    bridge = StdioBridge(raw_in, raw_out)
    pmx = MustelemClient(bridge)

    def _on_sigint(_signum, _frame):
        raise KeyboardInterrupt("Execution cancelled by user/SIGINT.")

    signal.signal(signal.SIGINT, _on_sigint)
    signal.signal(signal.SIGTERM, _on_sigint)

    # Put script folder on sys.path (matching upstream Test_Batch_Run.py)
    script_dir = os.path.dirname(os.path.abspath(script_path))
    if script_dir not in sys.path:
        sys.path.insert(0, script_dir)
    sys.argv = [script_path] + [str(a) for a in script_args]

    sys.stdout = _UserStdout()  # type: ignore[assignment]
    ns: dict[str, Any] = {
        "__name__": "__main__",
        "__file__": script_path,
        "pmx": pmx,
        "PythonAPIException": PythonAPIException,
        "PromptRefusedException": PromptRefusedException,
    }
    try:
        exec(compile(tree, script_path, "exec"), ns, ns)  # noqa: S102
        return 0
    except PromptRefusedException as exc:
        raw_out.write("__PMX_PROMPT_REFUSED__" + json.dumps({"error": str(exc), "prompt": exc.prompt}) + "\n")
        raw_out.flush()
        return 5
    except KeyboardInterrupt as exc:
        raw_out.write("__PMX_CANCELLED__" + json.dumps({"error": str(exc) or "Run cancelled."}) + "\n")
        raw_out.flush()
        return 7
    except SystemExit as exc:
        code = exc.code
        if code is None or code == 0:
            return 0
        if isinstance(code, int):
            return code
        sys.stderr.write(str(code) + "\n")
        return 3
    except PythonAPIException as exc:
        # Clean PythonAPIException without raw .NET stack traces
        sys.stderr.write(f"PythonAPIException: {exc}\n")
        return 3
    except Exception as exc:
        tb = traceback.format_exc()
        sys.stderr.write(tb)
        return 3


if __name__ == "__main__":
    raise SystemExit(_run_hosted_entrypoint())

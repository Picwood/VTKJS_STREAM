#!/usr/bin/env python3
"""HTTP acceptance of the real portable web host and isolated production renderers. Build first."""
import http.cookiejar
import hashlib
import io
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[1]
MESH = b"""*NODE
1,0,0,0
2,1,0,0
3,1,1,0
4,0,1,0
5,0,0,1
6,1,0,1
7,1,1,1
8,0,1,1
*ELEMENT,TYPE=C3D8,ELSET=SOLID
1,1,2,3,4,5,6,7,8
*NSET,NSET=LEFT
1,4,5,8
*NSET,NSET=RIGHT
2,3,6,7
"""


class Browser:
    def __init__(self, base):
        self.base = base
        self.jar = http.cookiejar.CookieJar()
        self.client = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(self.jar))
        self.revision = 0

    def request(self, path, body=None, method=None, headers=None, expected=200):
        method = method or ("POST" if body is not None else "GET")
        request_headers = {"X-Workspace-Request": "1", "If-Match": str(self.revision)}
        if isinstance(body, dict):
            body = json.dumps(body).encode()
            request_headers["Content-Type"] = "application/json"
        request_headers.update(headers or {})
        request = urllib.request.Request(self.base + path, data=body, method=method, headers=request_headers)
        try:
            response = self.client.open(request, timeout=45)
        except urllib.error.HTTPError as error:
            response = error
        with response:
            data = response.read()
            assert response.code == expected, (path, response.code, expected, data[:400])
            return data

    def describe(self):
        state = json.loads(self.request("/api/workspace"))
        self.revision = state["revision"]
        return state

    def edit(self, **edit):
        self.request("/api/workspace/edit", edit)
        return self.describe()


def material_lifecycle(browser):
    state = browser.describe()
    original_id = next(item["id"] for item in state["materialIdentities"] if item["name"] == "ELASTIC")
    section = state["sections"][0]["section"]
    before = browser.request("/api/workspace/download/project")
    create = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision,
              "name": "WEB_NEW", "youngsModulus": 500, "poissonsRatio": .2}
    created = json.loads(browser.request("/api/workspace/commands/material/create", create))
    material_id = created["receipt"]["materialId"]
    browser.describe()
    assert created["receipt"]["kind"] == "material.elastic.create/1" and material_id != original_id
    assert created["receipt"]["sourceSha256"].lower() == hashlib.sha256(before).hexdigest()
    assert created["receipt"]["resultSha256"].lower() == hashlib.sha256(browser.request("/api/workspace/download/project")).hexdigest()
    retry_headers = {"If-Match": str(create["expectedRevision"])}
    assert json.loads(browser.request("/api/workspace/commands/material/create", create, headers=retry_headers)) == created
    browser.request("/api/workspace/commands/material/create", dict(create, name="OTHER"), headers=retry_headers, expected=409)
    browser.request("/api/workspace/commands/material/create", dict(create, operationId=str(uuid.uuid4())), headers=retry_headers, expected=409)
    preserved = browser.request("/api/workspace/download/project")
    for name in [" WEB_BAD ", "Bad Name", "123", "web_new"]:
        browser.request("/api/workspace/commands/material/create", dict(create, operationId=str(uuid.uuid4()), expectedRevision=browser.revision, name=name), expected=400)
    assert preserved == browser.request("/api/workspace/download/project")
    browser.request("/api/workspace/commands/material/assign", {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision,
                    "sectionName": section, "materialId": material_id})
    assert browser.describe()["sections"][0]["material"] == "WEB_NEW"
    preserved = browser.request("/api/workspace/download/project")
    commands = json.loads(browser.request("/api/workspace/commands"))
    browser.request("/api/workspace/commands/material/remove", {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision,
                    "materialId": material_id}, expected=400)
    assert preserved == browser.request("/api/workspace/download/project")
    assert commands == json.loads(browser.request("/api/workspace/commands"))
    browser.edit(action="section-assign", name=section, region="ELASTIC")
    assert json.loads(browser.request("/api/workspace/commands"))[-1]["kind"] == "material.assign-solid-section/1"
    remove = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "materialId": material_id}
    browser.request("/api/workspace/commands/material/remove", dict(remove, cascade=True), expected=400)
    removed = json.loads(browser.request("/api/workspace/commands/material/remove", remove))
    assert removed["receipt"]["kind"] == "material.remove-unused/1" and removed["receipt"]["materialId"] == material_id
    assert all(item["id"] != material_id for item in browser.describe()["materialIdentities"])
    browser.request("/api/workspace/undo", b"")
    assert any(item["id"] == material_id for item in browser.describe()["materialIdentities"])
    retry_remove = json.loads(browser.request("/api/workspace/commands/material/remove", remove,
                              headers={"If-Match": str(remove["expectedRevision"])}))
    assert retry_remove["receipt"] == removed["receipt"] and retry_remove["revision"] == browser.revision
    assert any(item["id"] == material_id for item in browser.describe()["materialIdentities"])
    browser.request("/api/workspace/redo", b"")
    browser.describe()
    replacement = json.loads(browser.request("/api/workspace/commands/material/create",
                            dict(create, operationId=str(uuid.uuid4()), expectedRevision=browser.revision)))
    replacement_id = replacement["receipt"]["materialId"]
    assert replacement_id != material_id
    browser.describe()
    assert json.loads(browser.request("/api/workspace/commands/material/create", create, headers=retry_headers))["receipt"] == created["receipt"]
    browser.request("/api/workspace/commands/material/remove", remove, headers={"If-Match": str(remove["expectedRevision"])})
    browser.request("/api/workspace/commands/material/remove", dict(remove, operationId=str(uuid.uuid4()), expectedRevision=browser.revision), expected=409)
    assert any(item["id"] == replacement_id for item in browser.describe()["materialIdentities"])
    browser.request("/api/workspace/commands/material/remove", {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision,
                    "materialId": replacement_id})
    assert len(browser.describe()["materialIdentities"]) == 1


def section_lifecycle(browser):
    state = browser.describe()
    original = state["sections"][0]
    assert original["id"] == state["sectionIdentities"][0]["id"] and original["active"] is True
    material_id = state["materialIdentities"][0]["id"]
    region = state["sectionRegions"][0]
    before = browser.request("/api/workspace/download/project")

    def command(**values):
        return dict({"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision}, **values)

    rename = command(sectionId=original["id"], newName="WEB_CORE")
    renamed = json.loads(browser.request("/api/workspace/commands/section/rename", rename))
    receipt = renamed["receipt"]
    assert receipt["kind"] == "section.rename/1" and receipt["sectionId"] == original["id"] and receipt["previousName"] == original["section"]
    assert receipt["sourceSha256"].lower() == hashlib.sha256(before).hexdigest()
    assert receipt["resultSha256"].lower() == hashlib.sha256(browser.request("/api/workspace/download/project")).hexdigest()
    state = browser.describe()
    assert state["sections"][0]["section"] == "WEB_CORE" and state["sections"][0]["id"] == original["id"]
    assert state["currentCommandId"] == rename["operationId"]
    retry_headers = {"If-Match": str(rename["expectedRevision"])}
    assert json.loads(browser.request("/api/workspace/commands/section/rename", rename, headers=retry_headers)) == renamed
    browser.request("/api/workspace/commands/section/rename", dict(rename, newName="OTHER"), headers=retry_headers, expected=409)
    browser.request("/api/workspace/commands/section/rename", dict(rename, operationId=str(uuid.uuid4())), headers=retry_headers, expected=409)
    # The command revision and request revision must agree.
    browser.request("/api/workspace/commands/section/rename", command(sectionId=original["id"], newName="MISMATCH"),
                    headers={"If-Match": str(browser.revision + 1)}, expected=409)
    preserved = browser.request("/api/workspace/download/project")
    for name in ["WEB_CORE", " padded ", "", "x" * 129]:
        browser.request("/api/workspace/commands/section/rename", command(sectionId=original["id"], newName=name), expected=400)
    browser.request("/api/workspace/commands/section/rename", command(sectionId=str(uuid.uuid4()), newName="GHOST"), expected=409)
    browser.request("/api/workspace/commands/section/rename", command(sectionId=original["id"], newName="EXTRA", force=True), expected=400)
    assert preserved == browser.request("/api/workspace/download/project")

    # Assignment by section ID, after the rename made the original name stale.
    extra = json.loads(browser.request("/api/workspace/commands/material/create",
                       command(name="SECTION_MATERIAL", youngsModulus=700, poissonsRatio=.25)))["receipt"]["materialId"]
    browser.describe()
    browser.request("/api/workspace/commands/material/assign", command(sectionName=original["section"], materialId=extra), expected=400)
    browser.request("/api/workspace/commands/material/assign", command(sectionName=original["section"], sectionId=original["id"], materialId=extra), expected=409)
    assigned = json.loads(browser.request("/api/workspace/commands/material/assign", command(sectionId=original["id"], materialId=extra)))
    assert assigned["receipt"]["sectionId"] == original["id"] and assigned["receipt"]["materialId"] == extra
    assert browser.describe()["sections"][0]["material"] == "SECTION_MATERIAL"

    create = command(name="WEB_OVERRIDE", materialId=material_id, regionType=region["regionType"], region=region["name"])
    created = json.loads(browser.request("/api/workspace/commands/section/create", create))
    section_id = created["receipt"]["sectionId"]
    assert created["receipt"]["kind"] == "section.solid.create/1" and created["receipt"]["materialId"] == material_id
    state = browser.describe()
    assert [item["id"] for item in state["sectionIdentities"]] == [original["id"], section_id]
    assert state["sections"][1] == {"id": section_id, "section": "WEB_OVERRIDE", "region": region["name"],
                                   "regionType": region["regionType"], "material": state["materialIdentities"][0]["name"], "active": True}
    preserved = browser.request("/api/workspace/download/project")
    browser.request("/api/workspace/commands/section/create", command(name="web_override", materialId=material_id, regionType=region["regionType"], region=region["name"]), expected=400)
    browser.request("/api/workspace/commands/section/create", command(name="BAD_REGION", materialId=material_id, regionType=region["regionType"], region="MISSING"), expected=400)
    browser.request("/api/workspace/commands/section/create", command(name="BAD_TYPE", materialId=material_id, regionType="Nonsense", region=region["name"]), expected=400)
    browser.request("/api/workspace/commands/section/create", command(name="BAD_MATERIAL", materialId=str(uuid.uuid4()), regionType=region["regionType"], region=region["name"]), expected=409)
    assert preserved == browser.request("/api/workspace/download/project")

    deactivate = command(sectionId=section_id, active=False)
    assert json.loads(browser.request("/api/workspace/commands/section/active", deactivate))["receipt"]["kind"] == "section.set-active/1"
    assert browser.describe()["sections"][1]["active"] is False
    browser.request("/api/workspace/commands/section/active", command(sectionId=section_id, active=False), expected=400)
    browser.request("/api/workspace/commands/section/active", command(sectionId=section_id, active=True))
    assert browser.describe()["sections"][1]["active"] is True

    remove = command(sectionId=section_id)
    removed = json.loads(browser.request("/api/workspace/commands/section/remove", remove))
    assert removed["receipt"]["kind"] == "section.remove/1" and removed["receipt"]["sectionName"] == "WEB_OVERRIDE"
    assert [item["id"] for item in browser.describe()["sectionIdentities"]] == [original["id"]]
    browser.request("/api/workspace/undo", b"")
    assert any(item["id"] == section_id for item in browser.describe()["sectionIdentities"])
    retry = json.loads(browser.request("/api/workspace/commands/section/remove", remove, headers={"If-Match": str(remove["expectedRevision"])}))
    assert retry["receipt"] == removed["receipt"] and any(item["id"] == section_id for item in browser.describe()["sectionIdentities"])
    browser.request("/api/workspace/redo", b"")
    browser.describe()
    replacement = json.loads(browser.request("/api/workspace/commands/section/create", dict(create, operationId=str(uuid.uuid4()), expectedRevision=browser.revision)))
    assert replacement["receipt"]["sectionId"] != section_id
    browser.describe()
    browser.request("/api/workspace/commands/section/remove", command(sectionId=section_id), expected=409)
    browser.request("/api/workspace/commands/section/remove", command(sectionId=replacement["receipt"]["sectionId"]))
    browser.describe()

    # IDs survive download and reopen; restore the names the remaining checks expect.
    project = browser.request("/api/workspace/download/project")
    browser.request("/api/workspace/import", project, headers={"X-File-Extension": ".pma"})
    assert browser.describe()["sectionIdentities"] == [{"id": original["id"], "name": "WEB_CORE"}]
    browser.request("/api/workspace/commands/material/assign", command(sectionId=original["id"], materialId=material_id))
    browser.describe()
    browser.request("/api/workspace/commands/material/remove", command(materialId=extra))
    browser.describe()
    browser.request("/api/workspace/commands/section/rename", command(sectionId=original["id"], newName=original["section"]))
    state = browser.describe()
    assert state["sections"][0]["section"] == original["section"] and len(state["materialIdentities"]) == 1


def mesh_selection(browser):
    """Viewport selection requests against the unit cube: nodes 1-4 at z=0, 5-8 at z=1."""
    state = browser.describe()
    revision = browser.revision
    before = browser.request("/api/workspace/download/project")

    def pick(mode, point, triangle=(1, 2, 3), expected=200, **extra):
        body = dict({"mode": mode, "elementId": 1, "triangleNodes": list(triangle), "point": point}, **extra)
        reply = browser.request("/api/workspace/mesh-selection/nodes/pick", body, expected=expected)
        return json.loads(reply)["ids"] if expected == 200 else json.loads(reply)["message"]

    assert pick("node", [.9, .1, 0]) == [2]
    assert pick("element", [.9, .1, 0]) == list(range(1, 9))
    assert pick("part", [.9, .1, 0]) == list(range(1, 9))
    assert pick("face", [.9, .1, 0]) == [1, 2, 3, 4]
    assert pick("edge", [.5, .01, 0]) == [1, 2]
    # A cube face meets its neighbours at 90 degrees: the limit decides whether growth crosses the edge.
    assert pick("face-angle", [.9, .1, 0], angle=30) == [1, 2, 3, 4]
    assert pick("face-angle", [.9, .1, 0], angle=100) == list(range(1, 9))
    assert pick("edge-angle", [.5, .01, 0], angle=30) == [1, 2]
    # Rejections name their reason instead of the generic message, and change nothing.
    assert "exterior mesh face" in pick("face", [.5, .5, .5], triangle=(1, 2, 7), expected=400)
    assert "Unknown picked element" in pick("face", [.9, .1, 0], expected=400, elementId=99)
    assert "Choose Node" in pick("volume", [.9, .1, 0], expected=400)
    assert "angle" in pick("face-angle", [.9, .1, 0], expected=400, angle=181)

    def rectangle(mode, x, expected=200):
        corners = [[px, py, z] for z in (-1, 2) for px, py in ((x[0], -.5), (x[1], -.5), (x[1], 1.5), (x[0], 1.5))]
        reply = browser.request("/api/workspace/mesh-selection/nodes/rectangle", {"mode": mode, "corners": corners}, expected=expected)
        return json.loads(reply)["ids"] if expected == 200 else json.loads(reply)["message"]

    assert rectangle("node", (-.5, .5)) == [1, 4, 5, 8]
    assert rectangle("node", (-.5, 1.5)) == list(range(1, 9))
    assert rectangle("element", (-.5, .5)) == [] and rectangle("element", (-.5, 1.5)) == list(range(1, 9))
    assert rectangle("part", (-.5, .5)) == list(range(1, 9))
    assert "Node, Element or Part" in rectangle("face", (-.5, .5), expected=400)
    assert "degenerate" in rectangle("node", (.5, .5), expected=400)

    def ids(expression, expected=200):
        reply = browser.request("/api/workspace/mesh-selection/nodes/ids", {"expression": expression}, expected=expected)
        return json.loads(reply)["ids"] if expected == 200 else json.loads(reply)["message"]

    assert ids("1:3, 8") == [1, 2, 3, 8] and ids("2:8:3") == [2, 5, 8]
    assert "Unknown mesh node" in ids("9", expected=400) and "ascending" in ids("3:1", expected=400)
    assert json.loads(browser.request("/api/workspace/mesh-selection/nodes/universe"))["ids"] == list(range(1, 9))
    assert json.loads(browser.request("/api/workspace/mesh-selection/nodes/set?name=LEFT"))["ids"] == [1, 4, 5, 8]
    browser.request("/api/workspace/mesh-selection/nodes/set?name=MISSING", expected=400)
    # Selection is read-only and bound to the current revision.
    assert browser.describe()["revision"] == revision and before == browser.request("/api/workspace/download/project")
    browser.request("/api/workspace/mesh-selection/nodes/pick", {"mode": "node", "elementId": 1, "triangleNodes": [1, 2, 3], "point": [.9, .1, 0]},
                    headers={"If-Match": str(revision - 1)}, expected=409)
    browser.request("/api/workspace/mesh-selection/nodes/ids", {"expression": "1"}, headers={"X-Workspace-Request": "0"}, expected=403)

    # Apply a picked selection as a new set, then change the membership and name of that set.
    browser.edit(action="nodeset-add", name="PICKED", nodes=pick("face", [.9, .1, 0]))
    assert json.loads(browser.request("/api/workspace/mesh-selection/nodes/set?name=PICKED"))["ids"] == [1, 2, 3, 4]
    browser.edit(action="nodeset-save", name="PICKED", newName="PICKED_EDGE", nodes=pick("edge", [.5, .01, 0]))
    state = browser.describe()
    assert "PICKED_EDGE" in state["summary"]["nodeSets"] and "PICKED" not in state["summary"]["nodeSets"]
    assert json.loads(browser.request("/api/workspace/mesh-selection/nodes/set?name=PICKED_EDGE"))["ids"] == [1, 2]
    browser.request("/api/workspace/edit", {"action": "nodeset-save", "name": "PICKED_EDGE", "nodes": []}, expected=400)
    browser.request("/api/workspace/edit", {"action": "nodeset-save", "name": "MISSING", "nodes": [1]}, expected=400)
    browser.request("/api/workspace/undo", b"")
    assert "PICKED" in browser.describe()["summary"]["nodeSets"]
    browser.request("/api/workspace/undo", b"")
    assert "PICKED" not in browser.describe()["summary"]["nodeSets"]

    # Element targets: the same picks resolve to elements, as the desktop controller does.
    def elements(route, body=None, expected=200):
        reply = browser.request("/api/workspace/mesh-selection/elements/" + route, body, expected=expected)
        return json.loads(reply)["ids"] if expected == 200 else json.loads(reply)["message"]

    seed = {"elementId": 1, "triangleNodes": [1, 2, 3], "point": [.9, .1, 0], "angle": 30}
    for mode in ["node", "element", "edge", "face", "edge-angle", "face-angle", "part"]:
        assert elements("pick", dict(seed, mode=mode)) == [1], mode
    assert "exterior mesh face" in elements("pick", dict(seed, mode="element", triangleNodes=[1, 2, 7]), expected=400)
    corners = lambda x: [[px, py, z] for z in (-1, 2) for px, py in ((x[0], -.5), (x[1], -.5), (x[1], 1.5), (x[0], 1.5))]
    assert elements("rectangle", {"mode": "node", "corners": corners((-.5, .5))}) == [1]
    assert elements("rectangle", {"mode": "element", "corners": corners((-.5, .5))}) == []
    assert elements("rectangle", {"mode": "element", "corners": corners((-.5, 1.5))}) == [1]
    assert elements("rectangle", {"mode": "part", "corners": corners((-.5, .5))}) == [1]
    assert elements("ids", {"expression": "1"}) == [1] and "Unknown mesh element" in elements("ids", {"expression": "2"}, expected=400)
    assert elements("universe") == [1] and elements("set?name=SOLID") == [1]
    browser.request("/api/workspace/mesh-selection/edges/universe", expected=404)
    browser.edit(action="elementset-add", name="PICKED_ELEMENTS", elements=elements("pick", dict(seed, mode="face")))
    state = browser.describe()
    assert any(item["name"] == "PICKED_ELEMENTS" and item["elements"] == 1 for item in state["elementSets"])
    browser.edit(action="elementset-save", name="PICKED_ELEMENTS", newName="PICKED_RENAMED", elements=[1])
    assert [item["name"] for item in browser.describe()["elementSets"] if item["name"].startswith("PICKED")] == ["PICKED_RENAMED"]
    browser.request("/api/workspace/edit", {"action": "elementset-add", "name": "BAD", "elements": [99]}, expected=400)
    browser.request("/api/workspace/edit", {"action": "elementset-add", "name": "EMPTY", "elements": []}, expected=400)
    browser.request("/api/workspace/undo", b"")
    browser.describe()
    browser.request("/api/workspace/undo", b"")
    assert not any(item["name"].startswith("PICKED") for item in browser.describe()["elementSets"])

    # Face targets: exterior faces, encoded as elementId * 10 + face index like Prepomac's own surfaces.
    def faces(route, body=None, expected=200):
        reply = browser.request("/api/workspace/mesh-selection/faces/" + route, body, expected=expected)
        if expected != 200:
            return json.loads(reply)["message"]
        data = json.loads(reply)
        assert len(data["faceNodes"]) == len(data["ids"]) and all(len(item) == 4 for item in data["faceNodes"])
        return data

    bottom = faces("pick", dict(seed, mode="face"))
    assert len(bottom["ids"]) == 1 and bottom["ids"][0] // 10 == 1 and sorted(bottom["faceNodes"][0]) == [1, 2, 3, 4]
    assert len(faces("pick", dict(seed, mode="node"))["ids"]) == 3       # the three faces around node 2
    assert len(faces("pick", dict(seed, mode="edge", point=[.5, .01, 0]))["ids"]) == 2
    assert len(faces("pick", dict(seed, mode="element"))["ids"]) == 6
    assert len(faces("pick", dict(seed, mode="part"))["ids"]) == 6
    assert faces("pick", dict(seed, mode="face-angle", angle=100))["ids"] == faces("universe")["ids"]
    left = faces("rectangle", {"mode": "node", "corners": corners((-.5, .5))})
    assert len(left["ids"]) == 1 and sorted(left["faceNodes"][0]) == [1, 4, 5, 8]
    assert faces("rectangle", {"mode": "element", "corners": corners((-.5, .5))})["ids"] == []
    assert len(faces("rectangle", {"mode": "part", "corners": corners((-.5, .5))})["ids"]) == 6
    assert "not by ID" in faces("ids", {"expression": "1"}, expected=400)
    browser.edit(action="surface-add", name="PICKED_FACES", faces=bottom["ids"])
    listed = [item for item in browser.describe()["surfaces"] if item["name"] == "PICKED_FACES"]
    assert len(listed) == 1 and {key: listed[0][key] for key in ("name", "type", "faces")} == {"name": "PICKED_FACES", "type": "Element", "faces": 1}
    assert uuid.UUID(listed[0]["id"]) and listed[0]["dependents"] == []
    assert faces("set?name=PICKED_FACES")["ids"] == bottom["ids"]
    browser.edit(action="surface-save", name="PICKED_FACES", newName="PICKED_SIDES", faces=bottom["ids"] + left["ids"])
    assert [item["faces"] for item in browser.describe()["surfaces"] if item["name"] == "PICKED_SIDES"] == [2]
    browser.request("/api/workspace/edit", {"action": "surface-add", "name": "BAD", "faces": [999]}, expected=400)
    browser.request("/api/workspace/edit", {"action": "surface-add", "name": "BAD", "faces": [17]}, expected=400)
    browser.request("/api/workspace/undo", b"")
    browser.describe()
    browser.request("/api/workspace/undo", b"")
    assert not any(item["name"].startswith("PICKED") for item in browser.describe()["surfaces"])



def node_set_commands(browser):
    create = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "name": "NS_API", "nodeIds": "3,1,3"}
    created = json.loads(browser.request("/api/workspace/commands/nodeset/create", create))
    set_id = created["receipt"]["nodeSetId"]
    state = browser.describe()
    assert next(item["id"] for item in state["nodeSets"] if item["name"] == "NS_API") == set_id
    assert json.loads(browser.request("/api/workspace/mesh-selection/nodes/set?name=NS_API"))["ids"] == [1, 3]
    assert json.loads(browser.request("/api/workspace/commands/nodeset/create", create,
                      headers={"If-Match": str(create["expectedRevision"])})) == created
    browser.edit(action="support-add", name="NS_Hold", step="load-1", region="NS_API")
    rename = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "nodeSetId": set_id, "newName": "NS_API_RENAMED"}
    renamed = json.loads(browser.request("/api/workspace/commands/nodeset/update", rename))
    state = browser.describe()
    entry = next(item for item in state["nodeSets"] if item["id"] == set_id)
    assert entry["name"] == "NS_API_RENAMED" and any("NS_Hold" in use for use in entry["dependents"])
    before = browser.request("/api/workspace/download/project")
    commands = json.loads(browser.request("/api/workspace/commands"))
    remove = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "nodeSetId": set_id}
    browser.request("/api/workspace/commands/nodeset/remove", remove, expected=400)
    browser.request("/api/workspace/commands/nodeset/update", dict(rename, operationId=str(uuid.uuid4()), expectedRevision=browser.revision, nodeIds="999999"), expected=400)
    browser.request("/api/workspace/commands/nodeset/remove", dict(remove, cascade=True), expected=400)
    assert before == browser.request("/api/workspace/download/project") and commands == json.loads(browser.request("/api/workspace/commands"))
    update = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "nodeSetId": set_id, "nodeIds": "2,4"}
    changed = json.loads(browser.request("/api/workspace/commands/nodeset/update", update))
    browser.describe()
    assert json.loads(browser.request("/api/workspace/mesh-selection/nodes/set?name=NS_API_RENAMED"))["ids"] == [2, 4]
    browser.request("/api/workspace/undo", b"")
    browser.describe()
    assert json.loads(browser.request("/api/workspace/commands/nodeset/update", update, headers={"If-Match": str(update["expectedRevision"])}))["receipt"] == changed["receipt"]
    assert json.loads(browser.request("/api/workspace/mesh-selection/nodes/set?name=NS_API_RENAMED"))["ids"] == [1, 3]
    browser.request("/api/workspace/redo", b"")
    browser.describe()
    spare = dict(create, operationId=str(uuid.uuid4()), expectedRevision=browser.revision, name="NS_UNUSED", nodeIds="5,6")
    spare_id = json.loads(browser.request("/api/workspace/commands/nodeset/create", spare))["receipt"]["nodeSetId"]
    browser.describe()
    removal = dict(remove, operationId=str(uuid.uuid4()), expectedRevision=browser.revision, nodeSetId=spare_id)
    removed = json.loads(browser.request("/api/workspace/commands/nodeset/remove", removal))
    browser.describe()
    browser.request("/api/workspace/undo", b"")
    assert any(item["id"] == spare_id for item in browser.describe()["nodeSets"])
    assert json.loads(browser.request("/api/workspace/commands/nodeset/remove", removal, headers={"If-Match": str(removal["expectedRevision"])}))["receipt"] == removed["receipt"]
    assert any(item["id"] == spare_id for item in browser.describe()["nodeSets"])
    browser.request("/api/workspace/redo", b"")
    browser.describe()
    new_id = json.loads(browser.request("/api/workspace/commands/nodeset/create", dict(spare, operationId=str(uuid.uuid4()), expectedRevision=browser.revision)))["receipt"]["nodeSetId"]
    assert new_id != spare_id
    browser.describe()
    browser.request("/api/workspace/commands/nodeset/remove", dict(removal, operationId=str(uuid.uuid4()), expectedRevision=browser.revision), expected=409)
    assert json.loads(browser.request("/api/workspace/commands/nodeset/create", spare, headers={"If-Match": str(spare["expectedRevision"])}))["receipt"]["nodeSetId"] == spare_id
    assert any(item["id"] == new_id for item in browser.describe()["nodeSets"])



def element_set_commands(browser):
    create = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "name": "ES_API", "elementIds": "1,1"}
    created = json.loads(browser.request("/api/workspace/commands/elementset/create", create))
    set_id = created["receipt"]["elementSetId"]
    browser.describe()
    assert json.loads(browser.request("/api/workspace/commands/elementset/create", create, headers={"If-Match": str(create["expectedRevision"])})) == created
    material_id = browser.describe()["materialIdentities"][0]["id"]
    section = json.loads(browser.request("/api/workspace/commands/section/create", {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision,
                       "name": "ES_SECTION", "materialId": material_id, "regionType": "ElementSetName", "region": "ES_API"}))["receipt"]["sectionId"]
    browser.describe()
    update = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "elementSetId": set_id, "newName": "ES_API_RENAMED"}
    renamed = json.loads(browser.request("/api/workspace/commands/elementset/update", update))
    state = browser.describe()
    assert next(item for item in state["sections"] if item["id"] == section)["region"] == "ES_API_RENAMED"
    assert next(item for item in state["elementSets"] if item["id"] == set_id)["name"] == "ES_API_RENAMED"
    preserved = browser.request("/api/workspace/download/project")
    remove = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "elementSetId": set_id}
    browser.request("/api/workspace/commands/elementset/remove", remove, expected=400)
    browser.request("/api/workspace/commands/elementset/update", dict(update, operationId=str(uuid.uuid4()), expectedRevision=browser.revision, elementIds="999999"), expected=400)
    browser.request("/api/workspace/commands/elementset/remove", dict(remove, cascade=True), expected=400)
    assert preserved == browser.request("/api/workspace/download/project")
    browser.request("/api/workspace/commands/section/remove", {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "sectionId": section})
    browser.describe()
    remove = dict(remove, operationId=str(uuid.uuid4()), expectedRevision=browser.revision)
    removed = json.loads(browser.request("/api/workspace/commands/elementset/remove", remove))
    browser.describe()
    browser.request("/api/workspace/undo", b"")
    assert any(item["id"] == set_id for item in browser.describe()["elementSets"])
    assert json.loads(browser.request("/api/workspace/commands/elementset/remove", remove, headers={"If-Match": str(remove["expectedRevision"])}))["receipt"] == removed["receipt"]
    assert any(item["id"] == set_id for item in browser.describe()["elementSets"])
    browser.request("/api/workspace/redo", b"")
    browser.describe()
    recreated = json.loads(browser.request("/api/workspace/commands/elementset/create", dict(create, operationId=str(uuid.uuid4()), expectedRevision=browser.revision, name="ES_API_RENAMED")))
    new_id = recreated["receipt"]["elementSetId"]
    assert new_id != set_id
    browser.describe()
    browser.request("/api/workspace/commands/elementset/remove", dict(remove, operationId=str(uuid.uuid4()), expectedRevision=browser.revision), expected=409)
    assert json.loads(browser.request("/api/workspace/commands/elementset/create", create, headers={"If-Match": str(create["expectedRevision"])}))["receipt"] == created["receipt"]
    assert any(item["id"] == new_id for item in browser.describe()["elementSets"])
    browser.request("/api/workspace/commands/elementset/remove", {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "elementSetId": new_id})
    browser.describe()


def surface_commands(browser):
    create = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "name": "SU_API", "faceIds": "10,10"}
    created = json.loads(browser.request("/api/workspace/commands/surface/create", create))
    set_id = created["receipt"]["surfaceId"]
    browser.describe()
    assert json.loads(browser.request("/api/workspace/commands/surface/create", create, headers={"If-Match": str(create["expectedRevision"])})) == created
    update = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "surfaceId": set_id, "newName": "SU_API_RENAMED"}
    renamed = json.loads(browser.request("/api/workspace/commands/surface/update", update))
    state = browser.describe()
    assert next(item for item in state["surfaces"] if item["id"] == set_id)["name"] == "SU_API_RENAMED"
    preserved = browser.request("/api/workspace/download/project")
    remove = {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "surfaceId": set_id}
    loaded = next((item for item in state["surfaces"] if item["dependents"]), None)
    if loaded:
        browser.request("/api/workspace/commands/surface/remove", dict(remove, surfaceId=loaded["id"]), expected=400)
    browser.request("/api/workspace/commands/surface/update", dict(update, operationId=str(uuid.uuid4()), expectedRevision=browser.revision, faceIds="9999990"), expected=400)
    browser.request("/api/workspace/commands/surface/remove", dict(remove, cascade=True), expected=400)
    assert preserved == browser.request("/api/workspace/download/project")
    remove = dict(remove, operationId=str(uuid.uuid4()), expectedRevision=browser.revision)
    removed = json.loads(browser.request("/api/workspace/commands/surface/remove", remove))
    browser.describe()
    browser.request("/api/workspace/undo", b"")
    assert any(item["id"] == set_id for item in browser.describe()["surfaces"])
    assert json.loads(browser.request("/api/workspace/commands/surface/remove", remove, headers={"If-Match": str(remove["expectedRevision"])}))["receipt"] == removed["receipt"]
    assert any(item["id"] == set_id for item in browser.describe()["surfaces"])
    browser.request("/api/workspace/redo", b"")
    browser.describe()
    recreated = json.loads(browser.request("/api/workspace/commands/surface/create", dict(create, operationId=str(uuid.uuid4()), expectedRevision=browser.revision, name="SU_API_RENAMED")))
    new_id = recreated["receipt"]["surfaceId"]
    assert new_id != set_id
    browser.describe()
    browser.request("/api/workspace/commands/surface/remove", dict(remove, operationId=str(uuid.uuid4()), expectedRevision=browser.revision), expected=409)
    assert json.loads(browser.request("/api/workspace/commands/surface/create", create, headers={"If-Match": str(create["expectedRevision"])}))["receipt"] == created["receipt"]
    assert any(item["id"] == new_id for item in browser.describe()["surfaces"])
    browser.request("/api/workspace/commands/surface/remove", {"operationId": str(uuid.uuid4()), "expectedRevision": browser.revision, "surfaceId": new_id})
    browser.describe()


def inp_history(base):
    browser = Browser(base)
    browser.request('/api/workspace', b'', expected=204)
    deck = (ROOT / 'tests/parity/fixtures/static-history-abaqus.inp').read_bytes()
    headers = {'X-File-Extension': '.inp', 'X-Youngs-Modulus': '1000', 'X-Poissons-Ratio': '0', 'X-Inp-History-Dialect': 'Abaqus'}
    browser.request('/api/workspace/import', deck, headers=headers)
    state = browser.describe()
    assert [(step['name'], step['loads']) for step in state['steps']] == [('Load', 1), ('Hold', 1), ('Increase', 2), ('Release', 0)]
    saved = browser.request('/api/workspace/download/project')
    for body, values in [(deck, dict(headers, **{'X-Inp-History-Dialect': 'auto'})), (deck.replace(b'OP=MOD', b'OP=BAD'), headers)]:
        browser.request('/api/workspace/import', body, headers=values, expected=400)
        assert browser.describe()['revision'] == state['revision']
        assert browser.request('/api/workspace/download/project') == saved


    amplitude = (ROOT / 'tests/parity/fixtures/amplitude-total.inp').read_bytes()
    browser.request('/api/workspace/import', amplitude, headers=headers)
    state = browser.describe()
    assert [(step['name'], step['loads']) for step in state['steps']] == [('Load', 1), ('Hold', 1), ('Reload', 1)]
    exported = browser.request('/api/workspace/download/input').decode()
    assert '*Amplitude, Name=Pulse, Time=Total time' in exported
    assert exported.lower().count('amplitude=pulse') == 6
    saved = browser.request('/api/workspace/download/project')
    invalid = amplitude.replace(b'0,0,.5,1', b'0,NaN,.5,1')
    browser.request('/api/workspace/import', invalid, headers=headers, expected=400)
    assert browser.describe()['revision'] == state['revision']
    assert browser.request('/api/workspace/download/project') == saved


def failed_pma_imports(browser):
    headers = {"X-File-Extension": ".pma"}
    current = browser.describe()["revision"]
    original = browser.request("/api/workspace/download/project")
    browser.request("/api/workspace/import", b"", headers={**headers, "Content-Length": str(1024**3 + 1)}, expected=413)
    browser.request("/api/workspace/import", b"stale", headers={**headers, "If-Match": str(current - 1)}, expected=409)

    # The expanded size selects large-project preparation. The forged deck
    # checksum fails before the staged mesh is decoded.
    archive = io.BytesIO()
    block = b"x" * 1024**2
    payloads = [
        {"Name": "analysis.inp", "Length": 129 * len(block), "Sha256": "0" * 64},
        {"Name": "model.json", "Length": 2, "Sha256": hashlib.sha256(b"{}").hexdigest().upper()},
        {"Name": "model.mesh", "Length": 1, "Sha256": hashlib.sha256(b"x").hexdigest().upper()},
    ]
    with zipfile.ZipFile(archive, mode="w", compression=zipfile.ZIP_DEFLATED) as zip:
        zip.writestr("manifest.json", json.dumps({
            "Format": "prepomax-analysis-snapshot", "Version": 3,
            "Name": "Rejected staged project", "Payloads": payloads,
        }))
        with zip.open("analysis.inp", "w") as deck:
            for _ in range(129):
                deck.write(block)
        zip.writestr("model.json", b"{}")
        zip.writestr("model.mesh", b"x")
    browser.request("/api/workspace/import", archive.getvalue(), headers=headers, expected=400)
    assert browser.describe()["revision"] == current
    assert browser.request("/api/workspace/download/project") == original


def main():
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        port = probe.getsockname()[1]
    work_root = tempfile.mkdtemp(prefix="prepomax-web-acceptance-")
    env = dict(os.environ, PREPOMAX_WEB_PORT=str(port), PREPOMAX_WEB_WORK_ROOT=work_root)
    with tempfile.TemporaryFile() as log:
        process = subprocess.Popen(["bash", "scripts/start-web-workspace.sh"], cwd=ROOT, env=env, stdout=log, stderr=log)
        base = f"http://localhost:{port}"
        try:
            a, b, anonymous = Browser(base), Browser(base), Browser(base)
            deadline = time.monotonic() + 30
            while True:
                try:
                    anonymous.request("/workspace.html")
                    break
                except (urllib.error.URLError, ConnectionError):
                    if process.poll() is not None or time.monotonic() >= deadline:
                        log.seek(0)
                        raise RuntimeError(log.read().decode())
                    time.sleep(.1)
            inp_history(base)
            anonymous.request("/api/workspace", expected=401)
            a.request("/api/workspace", b"", headers={"Origin": "https://example.invalid"}, expected=403)
            for browser in (a, b):
                browser.request("/api/workspace", b"", expected=204)
            b.request("/api/workspace/edit", {"action": "section-assign", "name": "solid", "region": "ELASTIC"}, expected=409)
            b.request("/api/workspace/commands/material/create", {"operationId": str(uuid.uuid4()), "expectedRevision": 0,
                      "name": "EMPTY", "youngsModulus": 500, "poissonsRatio": .2}, expected=409)
            assert not b.describe()["hasProject"] and json.loads(b.request("/api/workspace/commands")) == []
            imported_deck = json.loads(a.request("/api/workspace/import", MESH + b"*MATERIAL,NAME=Ignored\n*ELASTIC,TYPE=ENGINEERING CONSTANTS\n200000,.3\n*UNSUPPORTED\nnot,,valid numeric data\n", headers={"X-File-Extension": ".inp", "X-Youngs-Modulus": "1000", "X-Poissons-Ratio": "0"}))
            assert any("*ELASTIC" in warning for warning in imported_deck["importWarnings"])
            assert any("*UNSUPPORTED" in warning for warning in imported_deck["importWarnings"])
            state = a.describe()
            a.request("/api/parity/snapshot", expected=404)
            assert state["summary"]["nodes"] == 8 and not b.describe()["hasProject"]
            assert state["tree"][0]["children"][0]["name"] == "Mesh"
            assert not state["fields"]
            failed_pma_imports(a)
            before = a.request("/api/workspace/download/project")
            a.request("/api/workspace/edit", {"action": "material-save", "name": "ELASTIC", "e": 3000, "nu": 0}, headers={"If-Match": "0"}, expected=409)
            a.request("/api/workspace/edit", {"action": "nodeset-add", "name": "INVALID", "nodes": [9999]}, expected=400)
            assert before == a.request("/api/workspace/download/project")
            command = {"operationId": str(uuid.uuid4()), "expectedRevision": a.revision,
                       "materialName": "ELASTIC", "youngsModulus": 2000}
            reply = json.loads(a.request("/api/workspace/commands/material", command))
            receipt = reply["receipt"]
            state = a.describe()
            assert state["materials"][0]["youngsModulus"] == 2000
            assert state["materials"][0]["poissonsRatio"] == 0
            assert state["currentCommandId"] == command["operationId"]
            edited = a.request("/api/workspace/download/project")
            assert receipt["sourceRevision"] == command["expectedRevision"] and receipt["committedRevision"] == a.revision
            assert receipt["sourceSha256"].lower() == hashlib.sha256(before).hexdigest()
            assert receipt["resultSha256"].lower() == hashlib.sha256(edited).hexdigest()
            assert json.loads(a.request("/api/workspace/commands")) == [receipt]
            assert json.loads(b.request("/api/workspace/commands")) == []
            anonymous.request("/api/workspace/commands", expected=401)
            retry_headers = {"If-Match": str(command["expectedRevision"])}
            assert json.loads(a.request("/api/workspace/commands/material", command, headers=retry_headers)) == reply
            a.request("/api/workspace/commands/material", dict(command, youngsModulus=3000), headers=retry_headers, expected=409)
            a.request("/api/workspace/commands/material", dict(command, operationId=str(uuid.uuid4())), headers=retry_headers, expected=409)
            # Unknown fields are rejected instead of accepting a silently incomplete patch.
            fresh = dict(command, operationId=str(uuid.uuid4()), expectedRevision=a.revision)
            a.request("/api/workspace/commands/material", dict(fresh, density=7.8), expected=400)
            a.request("/api/workspace/commands/material", dict(fresh, youngsModulus=-1), expected=400)
            a.request("/api/workspace/commands/material", fresh, headers={"If-Match": "0"}, expected=409)
            assert edited == a.request("/api/workspace/download/project")
            assert a.describe()["revision"] == reply["revision"]
            a.request("/api/workspace/undo", b"")
            assert a.describe()["materials"][0]["youngsModulus"] == 1000
            # An acknowledged retry after undo returns its original receipt; it does not redo.
            retried = json.loads(a.request("/api/workspace/commands/material", command, headers=retry_headers))
            assert retried["receipt"] == receipt and retried["revision"] == a.revision
            assert a.describe()["materials"][0]["youngsModulus"] == 1000
            a.request("/api/workspace/redo", b"")
            state = a.describe()
            assert state["currentCommandId"] == command["operationId"]
            material_id = state["materials"][0]["id"]
            assert receipt["materialId"] == material_id
            rename = {"operationId": str(uuid.uuid4()), "expectedRevision": a.revision,
                      "materialId": material_id, "newName": "ALLOY"}
            rename_reply = json.loads(a.request("/api/workspace/commands/material/rename", rename))
            state = a.describe()
            assert state["materials"][0]["name"] == "ALLOY" and state["materials"][0]["id"] == material_id
            assert all(section["material"] == "ALLOY" for section in state["sections"])
            preserved = a.request("/api/workspace/download/project")
            b.request("/api/workspace/import", preserved, headers={"X-File-Extension": ".pma"})
            assert b.describe()["materials"][0]["id"] == material_id
            assert json.loads(b.request("/api/workspace/commands")) == []
            b.edit(action="material-save", name="ALLOY", e=999, nu=0)
            assert a.describe()["materials"][0]["youngsModulus"] == 2000
            assert a.request("/api/workspace/download/project") == preserved
            a.request("/api/workspace/commands/material/rename", dict(rename, operationId=str(uuid.uuid4()), expectedRevision=a.revision, newName="Bad Name"), expected=400)
            a.request("/api/workspace/commands/material", {"operationId": str(uuid.uuid4()), "expectedRevision": a.revision,
                      "materialId": material_id, "materialName": "ELASTIC", "youngsModulus": 2001}, expected=409)
            a.request("/api/workspace/undo", b"")
            assert a.describe()["materials"][0]["name"] == "ELASTIC"
            retried = json.loads(a.request("/api/workspace/commands/material/rename", rename,
                                headers={"If-Match": str(rename["expectedRevision"])}))
            assert retried["receipt"] == rename_reply["receipt"]
            assert a.describe()["materials"][0]["name"] == "ELASTIC"
            a.request("/api/workspace/redo", b"")
            a.describe()
            a.request("/api/workspace/commands/material", {"operationId": str(uuid.uuid4()), "expectedRevision": a.revision,
                      "materialId": material_id, "youngsModulus": 2000})
            a.describe()
            a.request("/api/workspace/commands/material/rename", {"operationId": str(uuid.uuid4()), "expectedRevision": a.revision,
                      "materialId": material_id, "newName": "ELASTIC"})
            assert a.describe()["materials"][0]["id"] == material_id
            material_lifecycle(a)
            section_lifecycle(a)
            mesh_selection(a)
            node_set_commands(a)
            element_set_commands(a)
            surface_commands(a)
            a.edit(action="nodeset-add", name="WEB_RIGHT", nodes=[2, 3, 6, 7])
            a.edit(action="support-add", name="Fixed", step="load-1", region="LEFT")
            a.edit(action="force-add", name="Pull", step="load-1", region="WEB_RIGHT", f1=.25, f2=0, f3=0)
            deck = a.request("/api/workspace/download/input")
            assert b"*Cload" in deck or b"*CLOAD" in deck
            assert b"WEB_RIGHT" in deck and b"2000" in deck
            a.request("/api/workspace/undo", b"")
            assert not a.describe()["forces"]
            a.request("/api/workspace/redo", b"")
            assert len(a.describe()["forces"]) == 1
            frd = (ROOT / "portable/tests/fixtures/calculix/cube.frd").read_bytes()
            surface_ids_before_results = a.describe()["surfaceIdentities"]
            element_ids_before_results = a.describe()["elementSetIdentities"]
            a.request("/api/workspace/results", frd)
            state = a.describe()
            assert state["elementSetIdentities"] == element_ids_before_results
            assert state["surfaceIdentities"] == surface_ids_before_results
            field = next(i for i, item in enumerate(state["fields"]) if item["name"] == "DISP" and item["component"] == "U1")
            scene = json.loads(a.request("/api/workspace/scene", {"revision": a.revision, "field": field, "deformationScale": 100}))
            repeated_scene = json.loads(a.request("/api/workspace/scene", {"revision": a.revision, "field": field, "deformationScale": 100}))
            assert repeated_scene == scene, "unchanged display requests must reuse the workspace scene"
            assert a.describe() == a.describe(), "cached descriptions must retain the complete state"
            scene_path = "/api/v1/scenes/" + scene["sceneId"]
            manifest = json.loads(a.request(scene_path + "/manifest"))
            assert manifest["field"]["component"] == "U1" and scene["points"] == 8
            for resource in manifest["resources"]:
                payload = a.request(resource["uri"])
                assert len(payload) == resource["byteLength"]
                assert hashlib.sha256(payload).hexdigest().lower() == resource["sha256"].lower()
            alternate = next(i for i, item in enumerate(state["fields"]) if item["name"] == "STRESS" and item["component"] == "S11")
            changed = json.loads(a.request("/api/workspace/scene", {"revision": a.revision, "field": alternate, "deformationScale": 100}))
            assert changed["sceneId"] == scene["sceneId"] and changed["sceneRevision"] > scene["sceneRevision"]
            changed_manifest = json.loads(a.request(scene_path + "/manifest"))
            assert changed_manifest["field"]["component"] == "S11"
            geometry = {resource["resourceId"]: resource for resource in manifest["resources"] if resource["semantic"] != "pointScalars"}
            assert geometry == {resource["resourceId"]: resource for resource in changed_manifest["resources"] if resource["semantic"] != "pointScalars"}
            assert [resource for resource in manifest["resources"] if resource["semantic"] == "pointScalars"] != [
                resource for resource in changed_manifest["resources"] if resource["semantic"] == "pointScalars"]
            scene = json.loads(a.request("/api/workspace/scene", {"revision": a.revision, "field": field, "deformationScale": 0}))
            assert scene["sceneId"] != changed["sceneId"], "scale changes must replace the geometry"
            scene_path = "/api/v1/scenes/" + scene["sceneId"]
            b.request(scene_path + "/manifest", expected=404)
            anonymous.request(scene_path + "/manifest", expected=401)
            a.request("/api/v1/host/scene", b"forbidden", expected=404)
            tetra = (ROOT / "portable/tests/fixtures/import/tetra.inp").read_bytes()
            b.request("/api/workspace/import", tetra, headers={"X-File-Extension": ".inp", "X-Youngs-Modulus": "1000", "X-Poissons-Ratio": "0"})
            b.describe()
            unchanged = b.request("/api/workspace/download/project")
            b.request("/api/workspace/results", frd, expected=400)
            assert unchanged == b.request("/api/workspace/download/project")
            # A second real renderer cannot overwrite the first workspace's scene.
            b.request("/api/workspace/scene", {"revision": b.revision})
            assert json.loads(a.request(scene_path + "/manifest"))["field"]["component"] == "U1"
            solved = a.request("/api/workspace/download/project")
            a.edit(action="material-save", name="ELASTIC", e=2500, nu=0)
            assert not a.describe()["fields"]
            a.request(scene_path + "/manifest", expected=404)
            a.request("/api/workspace/undo", b"")
            assert a.describe()["fields"] and solved == a.request("/api/workspace/download/project")
            a.request("/api/workspace/import", b"not a project", headers={"X-File-Extension": ".pma"}, expected=400)
            assert solved == a.request("/api/workspace/download/project")
            print("PASS: browser ownership, CSRF, imports, material create/assign/remove lifecycle, section create/rename/activate/remove lifecycle, mesh selection of nodes, elements and faces by pick/rectangle/ID with node-set, element-set and surface create and edit, persisted material/section/node-set/element-set/surface IDs and typed region lifecycles, rename/reference repair, typed commands/receipts, stale/conflicting/unknown requests, retries after undo/recreation, production export, FRD compatibility, result invalidation, resource hashes and two isolated renderers.")
        finally:
            process.terminate()
            try:
                process.wait(timeout=20)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
            shutil.rmtree(work_root, ignore_errors=True)


if __name__ == "__main__":
    main()

"""Line of sight and walkability on a CS2 map, without the game.

    import geometry
    g = geometry.load("de_mirage")
    g.sees(feet_a, feet_b)      # bool[N] for arrays of N points (x, y, z at the feet)

The map data comes from the game server's files through MapExport and is kept outside the repo,
in $ARENA_LAB_DATA/maps (default ~/arena-lab-data/maps). Never commit it.

    python geometry.py de_mirage [--out folder] [--server folder]     # export again, e.g. after a game update
"""
import argparse, json, os, pathlib, subprocess
import numpy as np
from embreex.mesh_construction import TriangleMesh
from embreex.rtcore_scene import EmbreeScene

EYE, EYE_CROUCH, CHEST, CHEST_CROUCH = 64.0, 46.0, 45.0, 32.0
HEIGHT, HEIGHT_CROUCH, HALF, STEP = 72.0, 54.0, 15.5, 18.0
# The grid for the hull tests. A box of 31 units is narrower than one cell.
CELL = 32.0
# Where the 32x32 hull can rest: corners, edges and centre.
FOOT = np.array([(x, y) for x in (-HALF, 0, HALF) for y in (-HALF, 0, HALF)])


def data_dir():
    return pathlib.Path(os.environ.get("ARENA_LAB_DATA", pathlib.Path.home() / "arena-lab-data")) / "maps"


def export(name, out=None, server=None):
    out = pathlib.Path(out) if out else data_dir()
    dotnet = pathlib.Path.home() / ".dotnet" / "dotnet.exe"
    project = pathlib.Path(__file__).parent / "MapExport"
    command = [str(dotnet) if dotnet.exists() else "dotnet", "run", "--project", str(project), "--", name, str(out)]
    subprocess.run(command + ([str(server)] if server else []), check=True)


def blocks(attribute):
    """Returns (blocks sight and bullets, blocks players) for one collision attribute."""
    tags = set(attribute["interactAs"])
    if "csgo_grenadeclip" in tags:
        return False, False
    if tags & {"playerclip", "npcclip"}:
        return False, True
    # Glass, grates and ladders can be seen and shot through.
    sight = not tags & {"passbullets", "window"}
    player = "player" not in attribute["interactExclude"]
    return sight, player


def load(name, folder=None):
    folder = pathlib.Path(folder) if folder else data_dir()
    if not (folder / f"{name}.hull").exists():
        export(name, folder)
    return Geometry(name, folder)


def _points(p):
    return np.atleast_2d(np.asarray(p, np.float64))


def _scene(triangles):
    scene = EmbreeScene()
    TriangleMesh(scene, triangles.astype(np.float32))
    return scene


class _Grid:
    """Finds the items whose x/y bounds are near a small box."""

    def __init__(self, low, high):
        self.low, self.high = low, high
        self.origin = low[:, :2].min(0)
        first = ((low[:, :2] - self.origin) // CELL).astype(int)
        last = ((high[:, :2] - self.origin) // CELL).astype(int)
        self.shape = last.max(0) + 1
        cells, items = [], []
        for i, ((x0, y0), (x1, y1)) in enumerate(zip(first, last)):
            x, y = np.mgrid[x0:x1 + 1, y0:y1 + 1]
            cells.append((x * self.shape[1] + y).ravel())
            items.append(np.full(x.size, i))
        cells, items = np.concatenate(cells), np.concatenate(items)
        order = np.argsort(cells, kind="stable")
        self.items = items[order]
        self.start = np.searchsorted(cells[order], np.arange(self.shape.prod() + 1))

    def pairs(self, low, high):
        """(box, item) pairs whose bounds overlap. The boxes must be narrower than a cell."""
        boxes, items = [], []
        first = ((low[:, :2] - self.origin) // CELL).astype(int)
        last = ((high[:, :2] - self.origin) // CELL).astype(int)
        # A small box covers at most two cells each way.
        for dx, dy in ((0, 0), (0, 1), (1, 0), (1, 1)):
            x, y = first[:, 0] + dx, first[:, 1] + dy
            box = np.nonzero((x >= 0) & (y >= 0) & (x < self.shape[0]) & (y < self.shape[1])
                             & (x <= last[:, 0]) & (y <= last[:, 1]))[0]
            cell = x[box] * self.shape[1] + y[box]
            count = self.start[cell + 1] - self.start[cell]
            offset = np.arange(count.sum()) - np.repeat(np.cumsum(count) - count, count)
            boxes.append(np.repeat(box, count))
            items.append(self.items[np.repeat(self.start[cell], count) + offset])
        box, item = np.concatenate(boxes), np.concatenate(items)
        # One axis at a time, height first, because it rejects the most.
        for k in (2, 0, 1):
            keep = (self.low[item, k] <= high[box, k]) & (self.high[item, k] >= low[box, k])
            box, item = box[keep], item[keep]
        return box, item


def _touches(tri, half):
    """Separating axis test of triangles (M,3,3), relative to the box centre, against a box of this half size (M,3).
    The bounds are already known to overlap."""
    edges = tri[:, [1, 2, 0]] - tri
    normal = np.cross(edges[:, 0], edges[:, 1])
    hit = np.abs((normal * tri[:, 0]).sum(1)) <= (np.abs(normal) * half).sum(1)
    for axis in np.eye(3):
        for i in range(3):
            a = np.cross(axis, edges[:, i])
            d = np.einsum("mk,mvk->mv", a, tri)
            r = (np.abs(a) * half).sum(1)
            hit &= (d.min(1) <= r) & (d.max(1) >= -r)
    return hit


class Geometry:
    def __init__(self, name, folder):
        meta = json.loads((folder / f"{name}.json").read_text())
        tri = np.fromfile(folder / f"{name}.tri", "<f4").reshape(-1, 3, 3).astype(np.float64)
        attr = np.fromfile(folder / f"{name}.attr", "<u2")
        hull = np.fromfile(folder / f"{name}.hull", "<i4")
        kinds = np.array([blocks(a) for a in meta["attributes"]])
        sight, player = kinds[attr, 0], kinds[attr, 1]

        self.name, self.attributes, self.radar = name, meta["attributes"], meta["radar"]
        self.nav_corners = np.array(meta["nav"]["corners"]).reshape(-1, 3)
        self.nav_shapes = meta["nav"]["shapes"]
        self.triangles, self.attribute = tri, attr
        self._sight, self._player = _scene(tri[sight]), _scene(tri[player])
        self._solid = tri[player]
        self._grid = _Grid(self._solid.min(1), self._solid.max(1))
        self._load_hulls(tri[player & (hull >= 0)], hull[player & (hull >= 0)])

    def _load_hulls(self, tri, hull):
        ids, index = np.unique(hull, return_inverse=True)
        count = np.bincount(index)
        order = np.argsort(index, kind="stable")
        tri, index = tri[order], index[order]
        slot = np.arange(len(tri)) - np.repeat(np.cumsum(count) - count, count)
        low, high, centre = np.full((len(ids), 3), np.inf), np.full((len(ids), 3), -np.inf), np.zeros((len(ids), 3))
        np.minimum.at(low, index, tri.min(1))
        np.maximum.at(high, index, tri.max(1))
        np.add.at(centre, index, tri.mean(1))
        centre /= count[:, None]
        normal = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
        normal /= np.maximum(np.linalg.norm(normal, axis=1), 1e-9)[:, None]
        offset = (normal * tri[:, 0]).sum(1)
        flip = np.where((normal * centre[index]).sum(1) > offset, -1.0, 1.0)
        # Unused slots are planes that everything is behind.
        self._planes = np.zeros((len(ids), count.max(), 4))
        self._planes[:, :, 3] = 1
        self._planes[index, slot] = np.column_stack([normal * flip[:, None], offset * flip])
        self._hulls = _Grid(low, high)

    def _clear_line(self, scene, a, b):
        hit = scene.run(a.astype(np.float32), (b - a).astype(np.float32), dists=np.ones(len(a), np.float32), query="OCCLUDED")
        return np.asarray(hit) == -1

    def visible(self, a, b):
        a, b = np.broadcast_arrays(_points(a), _points(b))
        return self._clear_line(self._sight, a, b) if len(a) else np.zeros(0, bool)

    def sees(self, feet_a, feet_b, crouch_a=False, crouch_b=False):
        a, b = np.broadcast_arrays(_points(feet_a), _points(feet_b))
        eye, head = a.copy(), b.copy()
        eye[:, 2] += np.where(crouch_a, EYE_CROUCH, EYE)
        head[:, 2] += np.where(crouch_b, EYE_CROUCH, EYE)
        seen = self.visible(eye, head)
        rest = np.nonzero(~seen)[0]
        chest = b[rest].copy()
        chest[:, 2] += np.where(np.broadcast_to(crouch_b, len(b))[rest], CHEST_CROUCH, CHEST)
        seen[rest] = self.visible(eye[rest], chest)
        return seen

    def surely_sees(self, feet_a, feet_b, crouch_a=False, crouch_b=False):
        """Both see the head of the other, also when one of them is a little lower. The game can differ by a few units
        from this model, so use this when somebody must come into view, and sees() when somebody must stay hidden."""
        a, b = np.broadcast_arrays(_points(feet_a), _points(feet_b))
        a, b = a.copy(), b.copy()
        a[:, 2] += np.where(crouch_a, EYE_CROUCH, EYE)
        b[:, 2] += np.where(crouch_b, EYE_CROUCH, EYE)
        low = np.array([0, 0, 8.0])
        return self.visible(a, b) & self.visible(a - low, b) & self.visible(a, b - low)

    def shows(self, viewer, body, crouch=False, yaw=None, half=18.0):
        """True where somebody standing at viewer sees any part of a body: a shoulder, a foot, the top of the head,
        or the gun when the view of the body is known."""
        a, b = np.broadcast_arrays(_points(viewer), _points(body))
        n = len(a)
        eye = a + [0, 0, EYE]
        top = np.broadcast_to(np.where(crouch, EYE_CROUCH, EYE), n)
        d = b[:, :2] - a[:, :2]
        across = np.column_stack([-d[:, 1], d[:, 0]]) / np.maximum(np.hypot(*d.T), 1e-9)[:, None]
        seen = np.zeros(n, bool)
        for height in (top * 0 + 4, top * 0.4, top * 0.75, top + 5):
            for side in (-half, 0, half):
                p = b.copy()
                p[:, :2] += across * side
                p[:, 2] += height
                seen |= self.visible(eye, p)
        if yaw is not None:
            r = np.radians(np.broadcast_to(yaw, n))
            seen |= self.visible(eye, b + np.column_stack([np.cos(r) * 30, np.sin(r) * 30, top - 8]))
        return seen

    def floor(self, xyz):
        """The height a standing player would drop to: the highest floor under the 32x32 hull. NaN when there is none
        within 100 units below."""
        p = _points(xyz)
        if not len(p):
            return np.zeros(0)
        start = np.repeat(p, len(FOOT), 0)
        start[:, :2] += np.tile(FOOT, (len(p), 1))
        start[:, 2] += STEP
        down = np.zeros_like(start, dtype=np.float32)
        down[:, 2] = -(100 + STEP)
        out = self._player.run(start.astype(np.float32), down, dists=np.ones(len(start), np.float32), output=True)
        z = np.where(out["primID"] >= 0, start[:, 2] - out["tfar"] * (100 + STEP), -np.inf).reshape(len(p), -1).max(1)
        return np.where(np.isfinite(z), z, np.nan)

    def _free(self, feet, bottom, top):
        """True where the hull from feet+bottom to feet+top touches nothing solid."""
        free = np.ones(len(feet), bool)
        for first in range(0, len(feet), 4096):
            p = feet[first:first + 4096]
            low = p + [-HALF, -HALF, bottom]
            high = p + [HALF, HALF, top]
            centre, half = (low + high) / 2, (high - low) / 2
            box, item = self._grid.pairs(low, high)
            hit = _touches(self._solid[item] - centre[box, None], half[box])
            free[first + box[hit]] = False
            # A box that is wholly inside a big solid touches none of its sides.
            box, item = self._hulls.pairs(low, high)
            planes = self._planes[item]
            inside = (np.einsum("mpk,mk->mp", planes[:, :, :3], centre[box]) < planes[:, :, 3]).all(1)
            free[first + box[inside]] = False
        return free

    def can_stand(self, xyz, crouch=False):
        """Room for the hull at this place. It does not ask for a floor below: use floor() for that."""
        return self._free(_points(xyz), 2.0, (HEIGHT_CROUCH if crouch else HEIGHT) - 1)

    def can_walk(self, a, b):
        """A straight strafe from a to b on foot: steps and drops of up to 18 units, no jumping or crouching."""
        a, b = np.broadcast_arrays(_points(a), _points(b))
        count = np.maximum(np.ceil(np.linalg.norm(b[:, :2] - a[:, :2], axis=1) / 8).astype(int), 1)
        z = self.floor(a)
        ok = np.abs(z - a[:, 2]) <= STEP
        for k in range(1, count.max(initial=0) + 1):
            i = np.nonzero(ok & (k <= count))[0]
            if not len(i):
                continue
            p = a[i] + (b[i] - a[i]) * (k / count[i])[:, None]
            p[:, 2] = z[i]
            below = self.floor(p)
            good = np.abs(below - z[i]) <= STEP
            p[:, 2] = np.where(good, below, z[i])
            # The lowest 18 units can be stepped over, as in the game.
            good &= self._free(p, STEP, HEIGHT - 1)
            ok[i] = good
            z[i] = p[:, 2]
        return ok & (np.abs(z - b[:, 2]) <= STEP)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Export a map's geometry from the game server's files.")
    parser.add_argument("map")
    parser.add_argument("--out")
    parser.add_argument("--server")
    arguments = parser.parse_args()
    export(arguments.map, arguments.out, arguments.server)

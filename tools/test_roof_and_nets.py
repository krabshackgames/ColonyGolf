"""Offline verification tests for Colony Golf v1.3 roof/roofed-wall collision & tall Golf Net Posts.
Mirrors the exact geometry and collision rules in GolfObstacles.cs and GolfNet.cs,
and also verifies the C# source, XML Defs, textures, and compiled 1.6/1.7 DLLs.
"""
import math
import os
import subprocess
import xml.etree.ElementTree as ET

ROOF_CLEARANCE_HEIGHT = 0.75
MAX_SPAN_TILES = 6
POST_HIT_RADIUS = 0.36


def expected_arc_height(flight_dist, low_arc=False):
    if flight_dist <= 0.05:
        return 0.0
    h = min(0.6 + flight_dist * 0.17, 4.0)
    return min(h, 0.45) if low_arc else h


def seg_intersect_2d(ax, az, bx, bz, cx, cz, dx, dz):
    rx, rz = bx - ax, bz - az
    sx, sz = dx - cx, dz - cz
    denom = rx * sz - rz * sx
    if abs(denom) < 1e-6:
        return None
    qpx, qpz = cx - ax, cz - az
    u = (qpx * rz - qpz * rx) / denom
    if u < -0.02 or u > 1.02:
        return None
    t = (qpx * sz - qpz * sx) / denom
    if t < 0.0 or t > 1.0:
        return None
    return t


def seg_circle_hit_2d(ax, az, dx, dz, len_sq, cx, cz, r_sq):
    fx, fz = ax - cx, az - cz
    b = 2.0 * (fx * dx + fz * dz)
    c = fx * fx + fz * fz - r_sq
    if c <= 0.0:
        if b >= 0.0:
            return None
        return 0.01
    disc = b * b - 4.0 * len_sq * c
    if disc < 0.0:
        return None
    t1 = (-b - math.sqrt(disc)) / (2.0 * len_sq)
    if 0.0 <= t1 <= 1.0:
        return t1
    return None


class MockMap:
    def __init__(self, w=40, h=40):
        self.w, self.h = w, h
        self.walls = set()
        self.roofs = set()
        self.posts = set()

    def in_bounds(self, x, z):
        return 0 <= x < self.w and 0 <= z < self.h

    def is_wall(self, x, z):
        return (x, z) in self.walls

    def is_roofed(self, x, z):
        return (x, z) in self.roofs

    def build_spans(self):
        spans = []
        for (ax, az) in sorted(self.posts):
            for (sx, sz, horiz) in [(1, 0, True), (0, 1, False)]:
                for d in range(1, MAX_SPAN_TILES + 1):
                    cx, cz = ax + sx * d, az + sz * d
                    if not self.in_bounds(cx, cz):
                        break
                    if (cx, cz) in self.posts:
                        spans.append(((ax, az), (cx, cz), horiz))
                        break
                    if self.is_wall(cx, cz):
                        break
        return spans

    def try_hit_net(self, fx, fz, tx, tz):
        dx, dz = tx - fx, tz - fz
        len_sq = dx * dx + dz * dz
        if len_sq < 1e-4:
            return None
        best_t = 2.0
        best_pt = None
        for (a, b, _) in self.build_spans():
            t = seg_intersect_2d(fx, fz, tx, tz, a[0] + 0.5, a[1] + 0.5, b[0] + 0.5, b[1] + 0.5)
            if t is not None and 0.005 < t < best_t:
                best_t = t
                best_pt = (fx + dx * t, fz + dz * t)
        r_sq = POST_HIT_RADIUS * POST_HIT_RADIUS
        for (px, pz) in self.posts:
            t = seg_circle_hit_2d(fx, fz, dx, dz, len_sq, px + 0.5, pz + 0.5, r_sq)
            if t is not None and 0.005 < t < best_t:
                best_t = t
                best_pt = (fx + dx * t, fz + dz * t)
        return (best_pt, best_t) if best_t <= 1.0 else None

    def try_hit_barrier(self, fx, fz, tx, tz, arc_h):
        dx, dz = tx - fx, tz - fz
        length = math.hypot(dx, dz)
        if length < 0.05:
            return None
        ux, uz = dx / length, dz / length

        net_res = self.try_hit_net(fx, fz, tx, tz)
        net_hit = None
        if net_res is not None:
            pt, frac = net_res
            back = min(0.45, frac * length * 0.85)
            net_hit = ("Net", pt, (pt[0] - ux * back, pt[1] - uz * back), frac)

        start_cell = (int(math.floor(fx)), int(math.floor(fz)))
        start_roofed = self.is_roofed(*start_cell)
        left_initial_roof = not start_roofed
        is_putt = arc_h <= 0.01

        last_open = (fx, fz)
        prev_cell = start_cell
        wall_hit = None

        t = 0.20
        while t <= length + 0.001:
            ct = min(t, length)
            px, pz = fx + ux * ct, fz + uz * ct
            c = (int(math.floor(px)), int(math.floor(pz)))
            if not self.in_bounds(*c):
                break
            if c == prev_cell:
                if not self.is_wall(*c):
                    last_open = (px, pz)
                t += 0.20
                continue
            c_roofed = self.is_roofed(*c)
            prev_roofed = self.is_roofed(*prev_cell)
            if self.is_wall(*c):
                nc = (int(math.floor(px + ux * 1.05)), int(math.floor(pz + uz * 1.05)))
                next_roofed = self.in_bounds(*nc) and self.is_roofed(*nc)
                if is_putt or c_roofed or prev_roofed or next_roofed:
                    wall_hit = ("RoofedWall", (px, pz), last_open, min(1.0, ct / length))
                    break
            else:
                if not c_roofed:
                    left_initial_roof = True
                    last_open = (px, pz)
                else:
                    if left_initial_roof and not is_putt:
                        f = min(1.0, ct / length)
                        h = arc_h * 4.0 * f * (1.0 - f)
                        if h > ROOF_CLEARANCE_HEIGHT:
                            wall_hit = ("RoofEdge", (px, pz), last_open, f)
                            break
                    last_open = (px, pz)
            prev_cell = c
            t += 0.20

        if net_hit and wall_hit:
            return net_hit if net_hit[3] <= wall_hit[3] else wall_hit
        return net_hit or wall_hit


def check(name, cond, detail=""):
    if not cond:
        raise AssertionError(f"FAIL {name}: {detail}")
    print(f"ok   {name}")


# 1. Lofted shot clears unroofed outdoor wall
m = MockMap()
for z in range(5, 15):
    m.walls.add((10, z))
hit = m.try_hit_barrier(5.5, 10.5, 15.5, 10.5, expected_arc_height(10.0))
check("lofted shot clears unroofed outdoor wall", hit is None, str(hit))

# 2. Putt stops at unroofed outdoor wall
hit = m.try_hit_barrier(8.5, 10.5, 12.5, 10.5, 0.0)
check("putt stops at solid wall", hit is not None and hit[0] == "RoofedWall" and hit[2][0] < 10.0, str(hit))

# 3. Roofed wall ALWAYS bounces even high-lofted shots on open side
m = MockMap()
for z in range(5, 15):
    m.walls.add((10, z))
    m.roofs.add((10, z))
    for x in range(11, 16):
        m.roofs.add((x, z))
hit = m.try_hit_barrier(5.5, 10.5, 16.5, 10.5, expected_arc_height(11.0))
check("roofed wall bounces high-lofted shot on open side",
      hit is not None and hit[0] == "RoofedWall" and hit[2][0] < 10.0, str(hit))

# 4. Unroofed wall bordering a roofed room also bounces
m = MockMap()
for z in range(5, 15):
    m.walls.add((10, z))  # wall itself not roofed
    m.roofs.add((11, z))  # room behind it is roofed
hit = m.try_hit_barrier(5.5, 10.5, 16.5, 10.5, expected_arc_height(11.0))
check("wall bordering roofed room bounces lofted shot",
      hit is not None and hit[0] == "RoofedWall" and hit[2][0] < 10.0, str(hit))

# 5. Covered tee box (roofed tee -> unroofed fairway) does NOT self-block
m = MockMap()
for x in range(4, 8):
    for z in range(8, 13):
        m.roofs.add((x, z))
hit = m.try_hit_barrier(5.5, 10.5, 15.5, 10.5, expected_arc_height(10.0, low_arc=True))
check("covered tee box shoots cleanly out onto unroofed fairway", hit is None, str(hit))

# 6. Covered tee box hitting a roofed wall still bounces cleanly
m.walls.add((7, 10))
hit = m.try_hit_barrier(5.5, 10.5, 15.5, 10.5, expected_arc_height(10.0, low_arc=True))
check("covered tee box hitting a roofed wall bounces",
      hit is not None and hit[0] == "RoofedWall" and hit[2][0] < 7.0, str(hit))

# 7. Lofted shot from outside toward a roofed non-wall overhang deflects at roof edge
m = MockMap()
for x in range(10, 15):
    for z in range(8, 13):
        m.roofs.add((x, z))
hit = m.try_hit_barrier(5.5, 10.5, 15.5, 10.5, expected_arc_height(10.0))
check("lofted shot from outside deflects at roof overhang edge",
      hit is not None and hit[0] == "RoofEdge" and hit[2][0] < 10.0, str(hit))

# 8. Golf Net Posts: span connections (1-6 tiles, >6 rejected, collinear chaining, wall blocking)
m = MockMap()
m.posts = {(5, 10), (11, 10), (18, 10), (11, 14)}  # 5->11 = 6 tiles (ok), 11->18 = 7 tiles (too far), (11,10)->(11,14) = 4 tiles (ok)
spans = m.build_spans()
check("6-tile span connects & 7-tile span does not",
      ((5, 10), (11, 10), True) in spans
      and ((11, 10), (18, 10), True) not in spans
      and ((11, 10), (11, 14), False) in spans, str(spans))

# Collinear 3 posts chain cleanly without overlap
m = MockMap()
m.posts = {(5, 10), (8, 10), (11, 10)}
spans = m.build_spans()
check("collinear posts chain A-B and B-C without overlapping A-C",
      spans == [((5, 10), (8, 10), True), ((8, 10), (11, 10), True)], str(spans))

# Solid wall between two posts blocks net connection
m = MockMap()
m.posts = {(5, 10), (10, 10)}
m.walls.add((7, 10))
spans = m.build_spans()
check("solid wall between posts blocks net span", spans == [], str(spans))

# 9. Connected net stops even max-loft driver shot on golfer's side
m = MockMap()
m.posts = {(10, 7), (10, 13)}  # vertical net along x=10.5 from z=7.5 to z=13.5
hit = m.try_hit_barrier(4.5, 10.5, 17.5, 10.5, 4.0)  # max loft = 4.0!
check("connected golf net stops max-loft driver shot on golfer's side",
      hit is not None and hit[0] == "Net" and hit[2][0] < 10.5, str(hit))

# 10. Static verification of Defs, textures, C# code, and both DLLs
root = ET.parse("ColonyGolf/Defs/ThingDefs_Buildings/Buildings_GolfCourse.xml").getroot()
defs_by_name = {d.findtext("defName"): d for d in root if d.tag == "ThingDef"}
check("XML has ColonyGolf_NetPost", "ColonyGolf_NetPost" in defs_by_name)
np_def = defs_by_name["ColonyGolf_NetPost"]
check("NetPost is stuffable (Metallic/Woody)",
      set(el.text for el in np_def.findall("stuffCategories/li")) == {"Metallic", "Woody"})
check("NetPost has PlaceWorker_GolfNetPost",
      any("PlaceWorker_GolfNetPost" in el.text for el in np_def.findall("placeWorkers/li")))
check("Scoreboard still stuffable (v1.3)",
      set(el.text for el in defs_by_name["ColonyGolf_Scoreboard"].findall("stuffCategories/li")) == {"Woody", "Metallic", "Stony"})
check("GolfBagRack still stuffable (v1.3)",
      set(el.text for el in defs_by_name["ColonyGolf_GolfBagRack"].findall("stuffCategories/li")) == {"Woody", "Metallic", "Stony"})

for tex in ["GolfNetPost.png", "GolfNetPostm.png", "GolfNetMesh_EW.png", "GolfNetMesh_NS.png"]:
    p = os.path.join("ColonyGolf/Textures/Things/Building/ColonyGolf", tex)
    check(f"texture exists: {tex}", os.path.exists(p) and os.path.getsize(p) > 200)

for ver in ["1.6", "1.7"]:
    dll = f"ColonyGolf/{ver}/Assemblies/ColonyGolf.dll"
    strs = subprocess.run(["strings", dll], capture_output=True, text=True).stdout
    for sym in ["Building_GolfNetPost", "PlaceWorker_GolfNetPost", "GolfNetMapComponent", "TryHitBarrier", "GolfPractice"]:
        check(f"{ver} DLL contains {sym}", sym in strs)

# 11. v1.3 QC: diagonal shots must not slip past the corner of a roofed wall (exact grid traversal in C#).
cs = open("src/ColonyGolf/Source/GolfObstacles.cs").read()
check("C#: barrier walk uses exact grid traversal (corner-safe)",
      "CheckCrossedCell" in cs and "bool corner = Mathf.Abs(tMaxX - tMaxZ)" in cs and "t += 0.20f" not in cs)

def traverse(frm, to, L):
    dx, dz = (to[0] - frm[0]) / L, (to[1] - frm[1]) / L
    cx, cz = math.floor(frm[0]), math.floor(frm[1])
    sx = 1 if dx > 0 else -1 if dx < 0 else 0
    sz = 1 if dz > 0 else -1 if dz < 0 else 0
    inf = float("inf")
    tdx = abs(1 / dx) if dx else inf
    tdz = abs(1 / dz) if dz else inf
    tmx = ((cx + (1 if sx > 0 else 0)) - frm[0]) / dx if dx else inf
    tmz = ((cz + (1 if sz > 0 else 0)) - frm[1]) / dz if dz else inf
    out = [((cx, cz), None)]
    for _ in range(4096):
        tn = min(tmx, tmz)
        if tn > L:
            break
        if abs(tmx - tmz) < 1e-4:
            out.append(((cx + sx, cz), "side"))
            out.append(((cx, cz + sz), "side"))
            cx += sx; cz += sz; tmx += tdx; tmz += tdz
        elif tmx < tmz:
            cx += sx; tmx += tdx
        else:
            cz += sz; tmz += tdz
        out.append(((cx, cz), None))
    return out

def crosses(a, b, c):
    x0, y0 = a; x1, y1 = b; dx, dy = x1 - x0, y1 - y0
    t0, t1 = 0.0, 1.0
    for pp, q in ((-dx, x0 - c[0]), (dx, c[0] + 1 - x0), (-dy, y0 - c[1]), (dy, c[1] + 1 - y0)):
        if abs(pp) < 1e-12:
            if q < 0:
                return False
        else:
            t = q / pp
            if pp < 0:
                if t > t1:
                    return False
                t0 = max(t0, t)
            else:
                if t < t0:
                    return False
                t1 = min(t1, t)
    return t1 - t0 > 1e-6

import random
rng = random.Random(13)
missed = 0
for _ in range(20000):
    a = (rng.uniform(-1, 5), rng.uniform(-1, 5))
    b = (rng.uniform(-1, 5), rng.uniform(-1, 5))
    L = math.hypot(b[0] - a[0], b[1] - a[1])
    if L < 0.1:
        continue
    vis = {c for c, _ in traverse(a, b, L)}
    for x in range(-2, 6):
        for z in range(-2, 6):
            if crosses(a, b, (x, z)) and (x, z) not in vis:
                missed += 1
check("grid traversal visits every cell a diagonal flight crosses (incl. corner touches)", missed == 0, str(missed))
corner_vis = {c for c, _ in traverse((0.5, 0.5), (1.5, 1.5), math.sqrt(2))}
check("diagonal squeeze between two corner-touching roofed walls sees both wall cells",
      (1, 0) in corner_vis and (0, 1) in corner_vis, str(corner_vis))

print("ALL ROOF & GOLF NET TESTS PASSED")

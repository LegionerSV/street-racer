"""Generate the Winter Palace and the first street-tree meshes for the native game."""

import argparse
import io
import json
import math
import random
import struct
from array import array
from collections import defaultdict
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ORIGIN = (59.9404, 30.3137)
SPB_LONGITUDE_SCALE = 111320 * math.cos(math.radians(59.9345))
NATIVE = Path(__file__).resolve().parents[1] / "native/nevsky/assets/landmarks"
SOUTH = (.589, .807)
STREET_AXIS = (.807, -.589)
CORNICE = 20.7
WHITE = (1, 1, 1, 1)


def add(a, b):
    return tuple(x + y for x, y in zip(a, b))


def sub(a, b):
    return tuple(x - y for x, y in zip(a, b))


def mul(a, f):
    return tuple(v * f for v in a)


def cross(a, b):
    return (a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0])


def dot(a, b):
    return sum(x*y for x, y in zip(a, b))


def unit(v):
    return mul(v, 1 / math.sqrt(dot(v, v)))


def linear(hex_color):
    values = bytes.fromhex(hex_color)
    return tuple(v / 3294.6 if v < 11 else ((v / 255 + .055) / 1.055) ** 2.4 for v in values)


class Mesh:
    def __init__(self):
        self.parts = defaultdict(list)

    def tri(self, surface, points, uv=None, normal=None, color=WHITE):
        plane = cross(sub(points[1], points[0]), sub(points[2], points[0]))
        if dot(plane, plane) < 1e-12:
            return
        if normal is not None and dot(plane, normal) < 0:
            points = (points[0], points[2], points[1])
            uv = (uv[0], uv[2], uv[1]) if uv else None
            plane = mul(plane, -1)
        n = unit(plane)
        if uv is None:
            uv = [(p[0] * .38, p[2] * .38) if abs(n[1]) > .6 else
                  ((p[0] if abs(n[2]) > abs(n[0]) else p[2]) * .38, p[1] * .38) for p in points]
        self.parts[surface].extend((*p, *n, *t, *color) for p, t in zip(points, uv))

    def quad(self, surface, a, b, c, d, normal=None, color=WHITE, uv=None):
        self.tri(surface, (a, b, c), uv[:3] if uv else None, normal, color)
        self.tri(surface, (a, c, d), (uv[0], uv[2], uv[3]) if uv else None, normal, color)

    def frustum(self, surface, p, q, first, last, sides=8, color=WHITE):
        axis = unit(sub(q, p))
        right = unit(cross(axis, (0, 0, 1) if abs(axis[2]) < .8 else (1, 0, 0)))
        back = cross(axis, right)
        length = math.sqrt(dot(sub(q, p), sub(q, p)))
        for j in range(sides):
            u, v = j / sides, (j+1) / sides
            a = add(mul(right, math.cos(math.tau*u)), mul(back, math.sin(math.tau*u)))
            b = add(mul(right, math.cos(math.tau*v)), mul(back, math.sin(math.tau*v)))
            self.quad(surface, add(p, mul(a, first)), add(p, mul(b, first)),
                      add(q, mul(b, last)), add(q, mul(a, last)), add(a, b), color,
                      ((u, 0), (v, 0), (v, length*.6), (u, length*.6)))

    def profile(self, surface, at, levels, sides=8, color=WHITE):
        for (height, radius), (top, cap) in zip(levels, levels[1:]):
            self.frustum(surface, add(at, (0, height, 0)), add(at, (0, top, 0)), radius, cap, sides, color)


class Glb:
    def __init__(self):
        self.binary = bytearray()
        self.document = {"asset": {"version": "2.0", "generator": "Street Racer palace art"},
                         "scene": 0, "scenes": [{"nodes": []}], "nodes": [], "meshes": [],
                         "materials": [], "bufferViews": [], "accessors": [], "images": [],
                         "textures": [], "samplers": [{"wrapS": 10497, "wrapT": 10497, "minFilter": 9987}]}
        self.surfaces = {}

    def bytes(self, data, target=None):
        self.binary.extend(b"\0" * (-len(self.binary) % 4))
        index = len(self.document["bufferViews"])
        view = {"buffer": 0, "byteOffset": len(self.binary), "byteLength": len(data)}
        if target:
            view["target"] = target
        self.document["bufferViews"].append(view)
        self.binary.extend(data)
        return index

    def attribute(self, values, n, name, limits=False):
        a = array("f", (component for row in values for component in row))
        field = {"bufferView": self.bytes(a.tobytes(), 34962), "componentType": 5126,
                 "count": len(values), "type": name}
        if limits:
            field.update(min=[min(row[i] for row in values) for i in range(n)],
                         max=[max(row[i] for row in values) for i in range(n)])
        index = len(self.document["accessors"])
        self.document["accessors"].append(field)
        return index

    def texture(self, image):
        stream = io.BytesIO()
        image.save(stream, format="PNG")
        images = self.document["images"]
        textures = self.document["textures"]
        textures.append({"source": len(images), "sampler": 0})
        images.append({"bufferView": self.bytes(stream.getvalue()), "mimeType": "image/png"})
        return len(textures)-1

    def material(self, name, hex_color, roughness, metallic=0, texture=None, normal=None, mask=False):
        factor = (*linear(hex_color), 1)
        pbr = {"baseColorFactor": factor, "metallicFactor": metallic, "roughnessFactor": roughness}
        if texture is not None:
            pbr["baseColorTexture"] = {"index": texture}
        material = {"name": name, "pbrMetallicRoughness": pbr}
        if normal is not None:
            material["normalTexture"] = {"index": normal, "scale": .40}
        if mask:
            material.update(alphaMode="MASK", alphaCutoff=.49, doubleSided=True)
        self.surfaces[name] = len(self.document["materials"])
        self.document["materials"].append(material)

    def mesh(self, name, mesh, pivot=None):
        primitives = []
        for surface, rows in mesh.parts.items():
            vertices = list(dict.fromkeys(rows))
            by_vertex = {v: i for i, v in enumerate(vertices)}
            indices = array("I", (by_vertex[v] for v in rows))
            idx = len(self.document["accessors"])
            self.document["accessors"].append(
                {"bufferView": self.bytes(indices.tobytes(), 34963), "componentType": 5125,
                 "count": len(indices), "type": "SCALAR"})
            attributes = {
                "POSITION": self.attribute([sub(r[:3], pivot) if pivot else r[:3] for r in vertices], 3, "VEC3", True),
                "NORMAL": self.attribute([r[3:6] for r in vertices], 3, "VEC3"),
                "TEXCOORD_0": self.attribute([r[6:8] for r in vertices], 2, "VEC2"),
            }
            if any(r[8:] != WHITE for r in vertices):
                attributes["COLOR_0"] = self.attribute([r[8:] for r in vertices], 4, "VEC4")
            primitives.append({"attributes": attributes, "indices": idx, "material": self.surfaces[surface]})
        meshes, nodes = self.document["meshes"], self.document["nodes"]
        self.document["scenes"][0]["nodes"].append(len(nodes))
        node = {"name": name, "mesh": len(meshes)}
        if pivot is not None:
            node["translation"] = pivot
        nodes.append(node)
        meshes.append({"name": name, "primitives": primitives})
        print(f"{name}: {sum(len(p) for p in mesh.parts.values())//3:,} triangles")

    def write(self, file):
        self.binary.extend(b"\0" * (-len(self.binary) % 4))
        self.document["buffers"] = [{"byteLength": len(self.binary)}]
        payload = json.dumps(self.document, separators=(",", ":")).encode()
        payload += b" " * (-len(payload) % 4)
        file.write_bytes(struct.pack("<4sII", b"glTF", 2, 28+len(payload)+len(self.binary))
                         + struct.pack("<I4s", len(payload), b"JSON") + payload
                         + struct.pack("<I4s", len(self.binary), b"BIN\0") + self.binary)


def plaster():
    import numpy as np

    rng = np.random.default_rng(42)
    noise = rng.normal(0, 1, (256, 256))
    wave = np.arange(256)*math.tau/256
    noise += .74*np.sin(wave[None, :]*7 + wave[:, None]*3) + .43*np.cos(wave[None, :]*5-wave[:, None]*6)
    albedo = Image.fromarray(np.uint8(np.clip(243+noise*4.5, 216, 255))).convert("RGB")
    dx, dy = noise - np.roll(noise, 1, 1), noise - np.roll(noise, 1, 0)
    normal = Image.fromarray(np.uint8(np.stack((128+dx*4, 128+dy*4, np.full_like(dx, 252)), axis=2)))
    return albedo, normal


def palace_footprint(source):
    import osmium
    from shapely import from_wkb, transform
    from shapely.geometry.polygon import orient

    class Footprint(osmium.SimpleHandler):
        shape = None

        def area(self, area):
            if not area.from_way() and area.orig_id() == 69424:
                codec = osmium.geom.WKBFactory()
                shape = from_wkb(bytes.fromhex(codec.create_multipolygon(area)))
                if len(shape.geoms) != 1:
                    raise ValueError("Ожидался один связный контур Зимнего дворца.")
                self.shape = shape.geoms[0]

    handler = Footprint()
    handler.apply_file(str(source), locations=True)
    if handler.shape is None:
        raise ValueError("В исходнике нет контура Зимнего дворца (отношение OSM 69424).")
    local = transform(handler.shape, lambda xy: (xy - (ORIGIN[1], ORIGIN[0])) * (SPB_LONGITUDE_SCALE, -111320))
    if not 16000 < local.area < 34000 or len(local.interiors) < 5:
        raise ValueError("Неожиданные размеры контура Зимнего дворца.")
    return orient(local.simplify(.14, preserve_topology=True))


class Facade:
    def __init__(self, mesh, a, b):
        self.mesh = mesh
        self.a = a
        delta = sub(b, a)
        self.width = math.hypot(*delta)
        self.tangent = unit(delta)
        tx, tz = self.tangent
        self.out = (tz, 0, -tx)

    def at(self, x, y, d=0):
        tx, tz = self.tangent
        return (self.a[0]+tx*x+self.out[0]*d, y, self.a[1]+tz*x+self.out[2]*d)

    def quad(self, mat, a, b, c, d):
        self.mesh.quad(mat, self.at(*a), self.at(*b), self.at(*c), self.at(*d), self.out)

    def face(self, mat, x0, x1, y0, y1, depth=0):
        if x1 > x0 and y1 > y0:
            self.quad(mat, (x0,y0,depth), (x1,y0,depth), (x1,y1,depth), (x0,y1,depth))

    def lip(self, mat, x0, x1, y0, y1, depth, base=0):
        self.face(mat,x0,x1,y0,y1,depth)
        for x, direction in ((x0, -1), (x1, 1)):
            self.mesh.quad(mat, self.at(x,y0,base),self.at(x,y0,depth), self.at(x,y1,depth),self.at(x,y1,base),
                           (self.tangent[0]*direction,0,self.tangent[1]*direction))
        self.mesh.quad(mat,self.at(x0,y1,base),self.at(x1,y1,base),self.at(x1,y1,depth),self.at(x0,y1,depth),(0,1,0))
        self.mesh.quad(mat,self.at(x0,y0,base),self.at(x0,y0,depth),self.at(x1,y0,depth),self.at(x1,y0,base),(0,-1,0))

    def window(self, a, b, low, high, floor, ornament, variant, gilded):
        center = (a+b)*.5
        half = min((b-a)*.32, 1.06 if floor == 1 else .81)
        sill = low + (.8 if floor == 1 else 1.12)
        upper = min(high-.42, sill + (4.38 if floor == 1 else 2.89))
        rise = half * .82 if floor != 2 else .24
        spring = upper - rise
        source = self.window_outline(center, half, sill, spring, rise)
        jamb = .105 if floor == 2 else .13
        glass_half = half - jamb
        glass_sill = sill + .065
        glass_rise = rise - (.06 if floor == 2 else .10)
        glass_depth = (-.51, -.64, -.43)[floor]
        inset = self.window_outline(center, glass_half, glass_sill, spring, glass_rise)
        self.window_wall(a, b, low, high, source)
        mouth = [(x, y, .06) for x, y in source]
        jambs = [(x, y, glass_depth) for x, y in inset]
        self.reveal(mouth, jambs)
        self.reveal([(x, y, 0) for x, y in source], mouth)
        self.window_sash(center, glass_half, glass_sill, spring, glass_rise, inset, glass_depth, floor)

        rim = mouth
        for width, depth in ((.035,.13),(.082,.20),(.134,.17),(.195,.17),(.23,.015)):
            outer = [(x, y, depth) for x, y in
                     self.window_outline(center, half+width, sill-width, spring, rise+width)]
            self.rim("Limestone", rim, outer)
            rim = outer
        self.lip("Limestone",center-half-.24,center+half+.24,sill-.19,sill-.08,.27)
        self.lip("Limestone",center-half-.29,center+half+.29,sill-.09,sill+.022,.36)
        if ornament is not None:
            ornament.window_stucco(center, half, sill, spring, upper, floor, variant, gilded)

    @staticmethod
    def window_outline(center, half, sill, spring, rise, steps=10):
        arch = [(center + half*math.cos(math.pi*i/steps), spring + rise*math.sin(math.pi*i/steps))
                for i in range(steps+1)]
        return [(center-half,sill),(center+half,sill),*arch]

    def window_wall(self, a, b, low, high, opening):
        left, right, sill = opening[0][0], opening[1][0], opening[0][1]
        self.face("Plaster",a,left,low,high)
        self.face("Plaster",right,b,low,high)
        self.face("Plaster",left,right,low,sill)
        for (x,y),(xx,yy) in zip(opening[2:], opening[3:]):
            self.quad("Plaster",(x,y,0),(x,high,0),(xx,high,0),(xx,yy,0))

    def rim(self, material, inner, outer):
        for i in range(len(inner)):
            j = (i+1) % len(inner)
            self.quad(material, inner[i], inner[j], outer[j], outer[i])

    def reveal(self, outside, inside, bottom=True):
        tx, tz = self.tangent
        for i in range(0 if bottom else 1, len(outside)):
            j = (i+1) % len(outside)
            dx, dy = sub(outside[j][:2], outside[i][:2])
            inward = (-dy*tx, dx, -dy*tz)
            self.mesh.quad("ShadowStone", self.at(*outside[i]), self.at(*outside[j]),
                           self.at(*inside[j]), self.at(*inside[i]), add(inward, mul(self.out, .14*math.hypot(dx, dy))))

    def window_sash(self, center, half, sill, spring, rise, outline, depth, floor):
        self.face("Glazing",center-half,center+half,sill,spring,depth)
        for p,q in zip(outline[2:],outline[3:]):
            self.mesh.tri("Glazing",(self.at(center,spring,depth),self.at(*p,depth),self.at(*q,depth)),normal=self.out)
        frame = .057
        inner = self.window_outline(center,half-frame,sill+frame,spring,rise-frame)
        edge = [(x,y,depth+.045) for x,y in outline]
        self.rim("Joinery",[(x,y,depth+.042) for x,y in inner],edge)
        self.lip("Joinery",center-.036,center+.036,sill,spring+rise-.035,depth+.06,depth)
        for height in (.33,.66,1):
            y = sill + (spring-sill)*height
            width = .042 if height<1 else .078
            self.lip("Joinery",center-half,center+half,y-width/2,y+width/2,depth+.052,depth)
        if floor == 1:
            for side in (-1,1):
                x = center + side*half*.52
                self.face("Joinery",x-.02,x+.02,sill,spring,depth+.033)
            for angle in (math.pi*.26, math.pi*.74):
                x = center + half*math.cos(angle)*.93
                y = spring + rise*math.sin(angle)*.91
                self.stroke("Joinery",[(center,spring),(x,y)],((-.016,depth+.047),(.016,depth+.047)))

    def portal(self, a, b, low, high):
        center = (a+b)*.5
        half = (b-a)*.39
        upper = min(high-.42,low+4.38)
        rise = half*.82
        opening = self.window_outline(center,half,low,upper-rise,rise,8)
        self.window_wall(a,b,low,high,opening)
        self.reveal([(x,y,0) for x,y in opening],[(x,y,-.47) for x,y in opening],bottom=False)
        outer = self.window_outline(center,half+.17,low,upper-rise,rise+.17,8)
        self.rim("Limestone",[(x,y,.11) for x,y in opening],[(x,y,.19) for x,y in outer])

    def stroke(self, mat, path, profile):
        rings = []
        for i, point in enumerate(path):
            x, y = point
            dx, dy = unit(sub(path[min(i+1,len(path)-1)],path[max(0,i-1)]))
            rings.append([(x-dy*width,y+dx*width,depth) for width,depth in profile])
        for a,b in zip(rings,rings[1:]):
            for i in range(len(profile)-1):
                self.quad(mat,a[i],b[i],b[i+1],a[i+1])

    @staticmethod
    def rounded_trace(path):
        rounded = [path[0]]
        for a,b in zip(path,path[1:]):
            delta = sub(b,a)
            rounded.extend((add(a,mul(delta,.22)),add(a,mul(delta,.78))))
        return [*rounded,path[-1]]

    def shell(self, mat, x, y, width, height, depth):
        last = [(x,y,depth)]*13
        for scale in (.35,.72,1):
            row = []
            for i in range(13):
                angle = -1.46+2.92*i/12
                rib = 1 if i%2==0 else .93
                row.append((x+width*scale*rib*math.sin(angle),y+height*scale*rib*math.cos(angle),
                            depth+.095*math.sin(scale*2.35)*rib))
            for i in range(12):
                self.quad(mat,last[i],last[i+1],row[i+1],row[i])
            last = row

    def leaf(self, mat, base, tip, width, depth):
        dx, dy = sub(tip,base)
        length = math.hypot(dx,dy)
        side = (-dy/length,dx/length)
        previous = None
        for t, lobe in ((0,0),(.23,.70),(.43,1),(.62,.67),(.80,.51),(1,0)):
            bend = width*.32*math.sin(math.pi*t)
            center = add(add(base,(dx*t,dy*t)),mul(side,bend))
            left = add(center,mul(side,width*lobe))
            right = sub(center,mul(side,width*lobe*.88))
            row = [(*left,depth+.025*lobe),(*center,depth+.10*lobe),(*right,depth+.034*lobe)]
            if previous:
                self.quad(mat,previous[0],row[0],row[1],previous[1])
                self.quad(mat,previous[1],row[1],row[2],previous[2])
            previous = row

    def boss(self, mat, x, y, wide, high, depth, crown, sides, scalloped=False):
        for i in range(sides):
            sector = math.tau*i/sides
            next_sector = math.tau*(i+1)/sides

            def at(angle, index, radius, front):
                r = radius*(.86 if scalloped and index%2 else 1)
                return (x+wide*r*math.cos(angle),y+high*r*math.sin(angle),depth+front)

            rim, rim_next = at(sector,i,1,0), at(next_sector,i+1,1,0)
            rise, rise_next = at(sector,i,.67,crown*.73), at(next_sector,i+1,.67,crown*.73)
            self.quad(mat,rim,rim_next,rise_next,rise)
            self.mesh.tri(mat,(self.at(*rise),self.at(*rise_next),self.at(x,y,depth+crown)),normal=self.out)

    def window_stucco(self, x, half, sill, spring, top, floor, variant, gilded):
        if floor == 0:
            self.stroke("Limestone",[(x-.13,top+.035),(x-.105,top+.285),(x+.105,top+.285),(x+.13,top+.035)],
                        ((-.025,.22),(.015,.29),(.043,.16)))
            return
        if floor == 2:
            self.shell("Limestone",x,top+.112,half*.29,.285,.13)
            for side in (-1,1):
                self.leaf("Limestone",(x+side*.07,top+.17),(x+side*half*.71,top+.26),.072,.125)
            return

        trim = ((-.111,.036),(-.107,.22),(-.071,.31),(-.031,.252),
                (.021,.32),(.074,.36),(.11,.29),(.115,.031))
        scroll = [(1.37,0),(1.00,0),(.82,.09),(.68,.24),(.48,.39),(.32,.43),
                  (.20,.37),(.17,.28),(.22,.211),(.30,.226),(.32,.29)]
        if variant == 1:
            scroll = [(1.37,0),(1.01,0),(.80,.15),(.55,.35),(.34,.48),(.18,.48)]
        metal = "StuccoGilt" if gilded else "Limestone"
        for side in (-1,1):
            curve = self.rounded_trace([(x+side*half*a,top+.31+b) for a,b in scroll])
            self.stroke("Limestone",curve,trim)
            if variant != 1:
                self.boss("Limestone",x+side*half*.302,top+.571,.078,.073,.29,.085,8)
            self.lip("Limestone",x+side*half*1.14-.125,x+side*half*1.14+.125,
                     spring-.35,spring-.215,.235)
            self.leaf(metal,(x+side*.12,top+.13),(x+side*half*.91,top+.025),.113,.17)
            self.leaf(metal,(x+side*.17,top+.22),(x+side*half*.68,top+.29),.076,.19)
            self.leaf("Limestone",(x+side*.13,sill-.43),(x+side*half*.9,sill-.23),.092,.15)
        self.shell(metal,x,sill-.48,half*.48,.30,.15)
        if variant != 0:
            self.shell(metal,x,top+.18,half*.39,.36,.19)
            return
        self.boss(metal,x,top+.234,.24,.254,.16,.13,14,scalloped=True)
        self.boss(metal,x,top+.225,.127,.164,.24,.106,10)
        for side in (-1,1):
            self.boss(metal,x+side*.056,top+.251,.05,.024,.319,.035,6)
            self.boss(metal,x+side*.034,top+.204,.039,.037,.315,.035,7)
        self.boss(metal,x,top+.23,.034,.058,.332,.058,7)
        self.boss("ShadowStone",x,top+.169,.050,.014,.338,.010,6)

    def capital(self, x):
        for side in (-1,1):
            self.leaf("Limestone",(x+side*.04,17.92),(x+side*.47,18.42),.095,.55)
            scroll = [(x+side*a,y) for a,y in ((.12,18.25),(.30,18.44),(.49,18.45),
                      (.56,18.37),(.52,18.30),(.44,18.33))]
            self.stroke("Limestone",self.rounded_trace(scroll),((-.078,.45),(-.04,.64),(.033,.67),(.075,.46)))

    def columns(self, x, close):
        self.lip("Limestone",x-.35,x+.35,.35,5.92,.17)
        if close:
            self.mesh.profile("Limestone",self.at(x,6.21,.17),
                              [(0,.45),(.19,.45),(.30,.35),(.46,.29),(11.46,.23),(11.62,.35),(11.88,.41),(12.09,.41)],10)
        else:
            self.lip("Limestone",x-.27,x+.27,6.23,18.3,.24)
        self.lip("Limestone",x-.46,x+.46,18.14,18.53,.39)

    def flat_window(self, a, b, low, high, floor):
        x = (a+b)*.5
        half = min((b-a)*.31, 1.06 if floor == 1 else .81)
        sill = low + (.8 if floor == 1 else 1.12)
        cap = min(high-.42, sill + (4.38 if floor == 1 else 2.89))
        spring = cap - (.43 if floor != 2 else .21)
        self.face("Limestone",x-half-.17,x+half+.17,sill-.14,cap+.14,.12)
        self.face("Glazing",x-half,x+half,sill,spring,.15)
        for i in range(4):
            alpha,beta = math.pi*i/4,math.pi*(i+1)/4
            self.mesh.tri("Glazing",(self.at(x,spring,.15),
                self.at(x+half*math.cos(alpha),spring+(cap-spring)*math.sin(alpha),.15),
                self.at(x+half*math.cos(beta),spring+(cap-spring)*math.sin(beta),.15)),normal=self.out)
        self.face("Joinery",x-.038,x+.038,sill,spring,.17)


def polygons(value):
    return [value] if value.geom_type == "Polygon" else [p for p in value.geoms if p.geom_type == "Polygon"]


def roof(mesh, shape, high):
    from shapely import constrained_delaunay_triangles
    from shapely.geometry import Point

    inset = shape.buffer(-3.1, join_style=2)
    if inset.is_empty:
        inset = shape.buffer(-1.3, join_style=2)
    for part in (shape.difference(inset), inset):
        for polygon in polygons(part):
            for tri in constrained_delaunay_triangles(polygon).geoms:
                points = [(x,CORNICE+min(2.28,shape.boundary.distance(Point(x,z))*.75),z)
                          for x,z in list(tri.exterior.coords)[:3]]
                mesh.tri("StandingSeam",points,normal=(0,1,0))
    if high:
        for i, polygon in enumerate(polygons(inset.buffer(-2.2, join_style=2))):
            rim = list(polygon.exterior.coords)
            for x,z in rim[::max(2,len(rim)//6)]:
                mesh.profile("StandingSeam",(x,22.94,z),[(0,.62),(.72,.57),(.89,.71),(1.05,.14)],8)


def palace_mesh(shape, close, stucco=None):
    result = Mesh()
    for ring_index, ring in enumerate((shape.exterior,*shape.interiors)):
        for a,b in zip(ring.coords, list(ring.coords)[1:]):
            f = Facade(result,a,b)
            w = f.width
            detail = close and ring_index == 0
            f.face("Granite",0,w,-.96,.30,.103)
            bands = ((.35,.20,.14),(5.93,.16,.17),(6.13,.19,.28),(12.74,.19,.22),(12.99,.16,.33),
                     (18.6,.18,.21),(19.11,.22,.33),(19.69,.23,.49),(20,.19,.58),(20.23,.20,.41),(20.51,.19,.24))
            for y, h, depth in bands if detail else bands[2::3]:
                if detail:
                    f.lip("Limestone",0,w,y,y+h,depth)
                else:
                    f.face("Limestone",0,w,y,y+h,depth)
            mid = f.at(w*.5,0)
            square = ring_index == 0 and dot((f.out[0],f.out[2]),SOUTH) > .92
            axis = dot((mid[0],mid[2]),STREET_AXIS)
            monumental_entry = square and abs(axis-6)<20 and w>24
            bays = max(1, round(w/(4.52 if ring_index else 4.12)))
            for low,high in ((6.13,6.31),(13.04,13.14),(19.7,20.72)):
                f.face("Plaster",0,w,low,high)
            for bay in range(bays):
                left,right = w*bay/bays, w*(bay+1)/bays
                accent = monumental_entry and abs(bay-(bays-1)*.5)<1.55
                ornament = None
                if detail and right-left>=2.65 and stucco is not None:
                    x,_,z = f.at((left+right)*.5,0)
                    ornament = Facade(stucco[math.floor(x/36),math.floor(z/36)],a,b)
                for level,(low,high) in enumerate(((.30,6.13),(6.31,13.04),(13.14,19.70))):
                    if right-left < 2.65:
                        f.face("Plaster",left,right,low,high)
                    elif accent and level == 0:
                        f.portal(left,right,low,high)
                    elif detail:
                        variant = 0 if accent else (bay+int(axis/20))%3
                        f.window(left,right,low,high,level,ornament,variant,square and bay%5!=3)
                    else:
                        f.face("Plaster",left,right,low,high)
                        f.flat_window(left,right,low,high,level)
                if right-left>3 and (bay%2==0 or accent):
                    if detail:
                        f.columns(left+.22, True)
                        if ornament is not None:
                            ornament.capital(left+.22)
                    elif ring_index == 0:
                        f.face("Limestone",left+.02,left+.52,.35,18.3,.24)
            f.lip("Limestone",0,w,20.72,21.08,.21)
            f.face("StandingSeam",0,w,20.45,20.83,-.12)
            if ring_index or w<6:
                continue
            count = max(1,round(w/(7.4 if close else 9.0)))
            for i in range(count):
                x = w*(i+.48)/count
                f.lip("Limestone",x-.38,x+.38,21.08,21.54,.18,-.43)
                at = f.at(x,21.55,-.17)
                if not close:
                    result.profile("Patina",at,[(0,.27),(.84,.24),(1.43,.17),(1.82,.08)],5)
                elif i%3==1:
                    result.profile("Limestone",at,[(0,.22),(.26,.26),(.47,.35),(.76,.38),(.96,.27),
                                                    (1.04,.34),(1.18,.18),(1.34,.04)],8)
                else:
                    result.profile("Patina",at,[(0,.24),(.22,.25),(.57,.27),(.96,.20),(1.32,.224),
                                                 (1.45,.12),(1.79,.138),(1.94,.035)],7)
                    arm = add(at, (.29 if i%2 else -.29,.94,0))
                    result.frustum("Patina",add(at,(0,1.30,0)),arm,.108,.069,6)
            if monumental_entry:
                f.lip("Limestone",w*.44,w*.56,21.08,22.29,.35,-.49)
                f.lip("Gilt",w*.47,w*.53,22.29,22.54,.34)
                for i in range(12):
                    a,b = math.tau*i/12,math.tau*(i+1)/12
                    result.tri("Clock",(f.at(w*.5,21.77,.369),
                        f.at(w*.5+math.cos(a)*.46,21.77+math.sin(a)*.46,.369),
                        f.at(w*.5+math.cos(b)*.46,21.77+math.sin(b)*.46,.369)),normal=f.out)
    roof(result,shape,close)
    return result


def bark():
    import numpy as np

    rng = np.random.default_rng(73)
    data = rng.integers(10,96,(48,216),dtype=np.uint8)
    pattern = Image.fromarray(data).resize((256,256),Image.Resampling.BICUBIC).filter(ImageFilter.GaussianBlur(.35))
    p = np.asarray(pattern,dtype=float)
    colors = np.stack((p*.55+58,p*.46+46,p*.33+33),axis=2).astype(np.uint8)
    return Image.fromarray(colors)


def foliage():
    size = 512
    rng = random.Random(582)
    image = Image.new("RGBA",(size,size),(78,112,41,0))
    draw = ImageDraw.Draw(image)
    for i in range(238):
        x,y = rng.gauss(253,89),rng.gauss(248,89)
        if ((x-255)/240)**2 + ((y-245)/231)**2 >= 1:
            continue
        r = rng.uniform(11,31)
        angle = rng.uniform(0,math.tau)
        points = []
        for k in range(12):
            t = math.tau*k/12
            radius = (1 if k%2==0 else .87)*r
            u,v = math.cos(t)*radius,math.sin(t)*radius*.56
            points.append((x+u*math.cos(angle)-v*math.sin(angle),y+u*math.sin(angle)+v*math.cos(angle)))
        shade = rng.uniform(.72,1.31)
        color = (int(79*shade),int(114*shade),int(39*shade),255)
        draw.polygon(points,fill=color)
        draw.line((x-r*.62*math.cos(angle),y-r*.62*math.sin(angle),x+r*.62*math.cos(angle),y+r*.62*math.sin(angle)),
                  fill=(min(255,color[0]+14),min(255,color[1]+12),color[2]+9,255),width=1)
    return image


def tree_mesh(tall, close):
    rng = random.Random(1691 if tall else 457)
    mesh = Mesh()
    stem = [(0,-.08,0),(.07,2.7,-.08),(-.13,5.2,.18),(.16,7.23,-.27),(.27,9.45,-.58)]
    if not tall:
        stem[-1] = (.31,8.75,-.42)
    for a,b,x,y in zip(stem,stem[1:],(.31,.228,.151,.093),(.228,.151,.093,.027)):
        mesh.frustum("Bark",a,b,x,y,10 if close else 6)
    for i in range(6):
        angle = math.tau*i/6
        foot = (math.cos(angle)*.49,-.13,math.sin(angle)*.49)
        mesh.frustum("Bark",(0,.48,0),foot,.14,.012,6)
    limbs = 11
    for i in range(limbs):
        angle = i*2.399963 + rng.uniform(-.25,.25)
        dx,dz = math.cos(angle),math.sin(angle)
        lower = 4.7 + 4.1*i/(limbs-1)
        spread = (1.55 if tall else 2.85) * (.79+.28*rng.random()) * (1-(lower-5)/10)
        elbow = (dx*spread*.5, lower+rng.uniform(.39,1.34), dz*spread*.5)
        tip = (dx*spread*1.03, lower+rng.uniform(1.38,2.17), dz*spread*1.03)
        width = (.133 if close else .15) * (1-i/limbs*.63)
        mesh.frustum("Bark",(0,lower,0),elbow,width,width*.58,7 if close else 5)
        mesh.frustum("Bark",elbow,tip,width*.58,width*.16,6 if close else 5)
        for j in range(5):
            phi = angle + (j-2)*.47 + rng.uniform(-.22,.22)
            side = (math.cos(phi),rng.uniform(.4,.96),math.sin(phi))
            branch_origin = add(elbow,mul(sub(tip,elbow),rng.uniform(.22,.93)))
            terminal = add(branch_origin,mul(side,rng.uniform(.5,1.30)))
            if close:
                mesh.frustum("Bark",branch_origin,terminal,width*.38,.009,5)
            shade = rng.uniform(.72,1.05)
            size = rng.uniform(.92,1.43) * (1 if close else 1.16)
            for k in range(4):
                size_factor = rng.uniform(.85,1.17)
                az = phi + k*math.pi*.61
                right = (math.cos(az)*size*.88, rng.uniform(-.37,.37),math.sin(az)*size*.88)
                up = (rng.uniform(-.33,.33),size*size_factor,rng.uniform(-.33,.33))
                center = add(terminal,(rng.uniform(-.49,.49),rng.uniform(-.53,.62),rng.uniform(-.49,.49)))
                if close or (j%2==0 and k<2):
                    mesh.quad("Leaves",sub(sub(center,right),up),add(sub(center,up),right),
                              add(add(center,up),right),add(sub(center,right),up),color=(shade,shade,shade*.94,1),
                              uv=((0,1),(1,1),(1,0),(0,0)))
    return mesh


def birch_bark():
    rng = random.Random(495)
    image = Image.new("RGB", (192, 256))
    for y in range(image.height):
        for x in range(image.width):
            grain = 226 + 8 * math.sin(x * .25) + rng.randrange(-8, 9)
            image.putpixel((x, y), (int(grain), int(grain - 4), int(grain - 14)))
    draw = ImageDraw.Draw(image)
    for i in range(145):
        x, y = rng.randrange(192), rng.randrange(256)
        length = rng.randrange(4, 33)
        h = rng.choices((1, 2, 4, 7), (5, 6, 3, 1))[0]
        shade = rng.randrange(57, 141)
        for wrapped in (x - 192, x):
            draw.polygon(((wrapped, y + h), (wrapped + length * .22, y),
                          (wrapped + length * .76, y + h * .14), (wrapped + length, y + h * .6),
                          (wrapped + length * .34, y + h * 1.24)), fill=(shade, shade - 4, shade - 10))
    return image


def birch_mesh(close):
    rng = random.Random(7051)
    mesh = Mesh()
    stem = [(0, -.09, 0), (.06, 1.9, -.06), (-.09, 4.1, .05),
            (.06, 6.1, .18), (.23, 8.6, .08), (.38, 10.77, -.18)]
    for a, b, base, tip in zip(stem, stem[1:], (.267, .179, .121, .077, .042), (.179, .121, .077, .042, .01)):
        mesh.frustum("BirchBark", a, b, base, tip, 9 if close else 5)
    fork = [(-.09, 4.1, .05), (-.43, 6.75, -.25), (-.84, 9.16, -.18), (-1.02, 10.01, -.2)]
    for a, b, base, tip in zip(fork, fork[1:], (.085, .061, .031), (.061, .031, .005)):
        mesh.frustum("BirchBark", a, b, base, tip, 8 if close else 5)
    for i in range(14):
        angle = i * 2.399963 + rng.uniform(-.35, .35)
        y = 4.75 + i * .396
        start = ((-.16 if i % 3 == 0 else .03), y, .06)
        radius = (2.65 - i * .105) * rng.uniform(.72, 1.16)
        arm = (math.cos(angle), 0, math.sin(angle))
        bend = add(start, add(mul(arm, radius * .57), (0, rng.uniform(.72, 1.22), 0)))
        tip = add(start, add(mul(arm, radius), (0, rng.uniform(.48, 1.06), 0)))
        girth = .077 - i * .0035
        mesh.frustum("BirchBark", start, bend, girth, girth * .58, 6 if close else 4)
        mesh.frustum("BirchBark", bend, tip, girth * .58, .007, 5 if close else 4)
        for j in range(5):
            phi = angle + (j - 2) * .55 + rng.uniform(-.21, .21)
            base = add(bend, mul(sub(tip, bend), rng.uniform(.05, 1)))
            end = add(base, (math.cos(phi) * .64, rng.uniform(-.6, .22), math.sin(phi) * .64))
            if close:
                mesh.frustum("BirchBark", base, end, .018, .003, 4)
            width = rng.uniform(.55, .91) * (1 if close else 1.24)
            up = (0, rng.uniform(.72, 1.04), .07)
            tint = rng.uniform(.76, 1)
            for k in range(3):
                az = phi + k * 1.93
                right = (math.cos(az) * width, rng.uniform(-.18, .18), math.sin(az) * width)
                if close or j % 2 == 0 and k < 2:
                    mesh.quad("BirchLeaves", sub(sub(end, right), up), add(sub(end, up), right),
                              add(add(end, up), right), add(sub(end, right), up),
                              color=(tint, tint, tint, 1), uv=((0, 1), (1, 1), (1, 0), (0, 0)))
    return mesh


def spruce_foliage():
    rng = random.Random(801)
    image = Image.new("RGBA", (256, 192), (62, 89, 46, 0))
    draw = ImageDraw.Draw(image)
    draw.line(((8, 100), (159, 93), (242, 89)), fill=(70, 77, 42, 255), width=4)
    for step in range(21):
        x = 25 + step * 10
        for side in (-1, 1):
            spread = (77 - step * 3.05) * rng.uniform(.49, 1.05)
            start = (x, 97 - step * .39)
            tip = (min(253, x + rng.uniform(11, 34)), start[1] + side * spread)
            shade = rng.uniform(.67, 1.26)
            green = (int(58 * shade), int(88 * shade), int(43 * shade), 255)
            draw.polygon((start, (x + 5, start[1] + side * 9), tip,
                          (tip[0] - 18, tip[1] - side * 1.8)), fill=green)
            for needle in range(14):
                point = add(start, mul(sub(tip, start), needle / 14))
                end = add(point, (rng.uniform(-9, 6), side * rng.uniform(5, 16)))
                draw.line((point, end), fill=green, width=2)
    return image


def spruce_mesh(close):
    rng = random.Random(982)
    mesh = Mesh()

    def card(start, end, side, shade):
        mesh.quad("SpruceNeedles", sub(start, side), sub(end, side), add(end, side), add(start, side),
                  color=(shade, shade, shade, 1), uv=((0, 1), (1, 1), (1, 0), (0, 0)))

    mesh.profile("SpruceBark", (0, 0, 0),
                 [(-.11, .277), (2.6, .191), (5.9, .113), (8.85, .049), (11.52, .006)], 9 if close else 5)
    for tier in range(12):
        y = 1.97 + tier * .82
        radius = (3.28 - tier * .245) * (1 - .16 * (tier == 0))
        count = 7 if tier < 7 else 5
        for j in range(count):
            angle = j * math.tau / count + tier * .68 + rng.uniform(-.24, .24)
            outward = (math.cos(angle), 0, math.sin(angle))
            across = (math.sin(angle), 0, -math.cos(angle))
            length = radius * rng.uniform(.76, 1.22)
            p = (0, y + rng.uniform(-.21, .21), 0)
            elbow = add(p, add(mul(outward, length * .57), (0, -.2 - length * .091, 0)))
            tip = add(p, add(mul(outward, length), (0, rng.uniform(-.08, .27), 0)))
            if close and tier < 9:
                mesh.frustum("SpruceBark", p, elbow, length * .028, length * .014, 4)
                mesh.frustum("SpruceBark", elbow, tip, length * .014, .004, 4)
            shade = rng.uniform(.74, 1.08)
            start = add(p, mul(outward, -length * .13))
            end = add(tip, mul(outward, length * .22))
            skirt = add(mul(across, length * .36), (0, length * .18, 0))
            card(start, end, skirt, shade)
            fringe = add(mul(across, -length * .15), (0, length * .29 + .025, 0))
            card(start, end, fringe, shade * .91)
            if close and tier < 9:
                offset = mul(across, length * .29 * (-1 if j % 2 else 1))
                card(add(elbow, mul(outward, -length * .28)), add(tip, offset), mul(skirt, .66), shade * .95)

    return mesh


def build_park_trees(output):
    trees = Glb()
    trees.material("BirchBark", "fffaf0", .91, texture=trees.texture(birch_bark()))
    trees.material("BirchLeaves", "ddebab", .9, texture=trees.texture(foliage()), mask=True)
    trees.material("SpruceBark", "544a39", .93)
    trees.material("SpruceNeedles", "c6d6b7", .9, texture=trees.texture(spruce_foliage()), mask=True)
    for name, make_mesh in (("Birch", birch_mesh), ("Spruce", spruce_mesh)):
        for close in (True, False):
            trees.mesh(name + ("Near" if close else "Far"), make_mesh(close))
    trees.write(output / "park-trees.glb")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("extract",type=Path,nargs="?")
    parser.add_argument("--out",type=Path,default=NATIVE)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--facade-only",action="store_true",help="Обновить модель дворца без пересборки деревьев.")
    mode.add_argument("--park-trees-only",action="store_true",help="Собрать берёзу и ель без картографических данных.")
    args = parser.parse_args()
    if not args.park_trees_only and args.extract is None:
        parser.error("Укажите картографическую выгрузку или --park-trees-only.")
    args.out.mkdir(parents=True,exist_ok=True)
    if args.park_trees_only:
        build_park_trees(args.out)
        return
    shape = palace_footprint(args.extract)
    palace = Glb()
    stone, normal = plaster()
    stone_id, normal_id = palace.texture(stone), palace.texture(normal)
    palace.material("Plaster","79ad96",.82,texture=stone_id,normal=normal_id)
    palace.material("Limestone","e5decc",.77,texture=stone_id,normal=normal_id)
    palace.material("Granite","ac9b8b",.73,texture=stone_id,normal=normal_id)
    palace.material("ShadowStone","a6aa96",.9)
    palace.material("StandingSeam","586f63",.54,.22,texture=stone_id,normal=normal_id)
    palace.material("Glazing","3d5354",.23,.32)
    palace.material("Joinery","babeab",.74)
    palace.material("Gilt","c2a15b",.37,.64)
    palace.material("StuccoGilt","bc9654",.63,.32)
    palace.material("Patina","849383",.82)
    palace.material("Clock","303e3a",.75)
    stucco = defaultdict(Mesh)
    palace.mesh("PalaceNear",palace_mesh(shape,True,stucco))
    palace.mesh("PalaceFar",palace_mesh(shape,False))
    for i, ((x,z),mesh) in enumerate(sorted(stucco.items())):
        palace.mesh(f"PalaceStucco{i:02}",mesh,((x+.5)*36,0,(z+.5)*36))
    palace.write(args.out/"winter-palace.glb")
    if args.facade_only:
        return
    trees = Glb()
    trees.material("Bark","e1d3c2",.89,texture=trees.texture(bark()))
    trees.material("Leaves","e5edb1",.9,texture=trees.texture(foliage()),mask=True)
    for name,tall in (("Linden",False),("Maple",True)):
        for close in (True,False):
            trees.mesh(name+("Near" if close else "Far"),tree_mesh(tall,close))
    trees.write(args.out/"palace-trees.glb")
    build_park_trees(args.out)


if __name__ == "__main__":
    main()


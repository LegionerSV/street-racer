"""Build the two Petersburg transit assets. Run with Blender -b --python ... -- ASSETS MASTERS.

NEFAZ data: https://kkamaz.ru/sites/default/files/avtobus_nefaz-5299-40-57_na_kpg.pdf
NEFAZ cab and rear: https://busphoto.eu/photo/678533/ and https://ttransport.ru/photo/349228.html
Tram data and side elevation: https://pk-ts.org/produkciya/l-venok/ and https://eltroll2.ru/tram/71_911EM.php
Petersburg cab and rear: https://ttransport.ru/photo/362271.html and https://ttransport.ru/photo/318251.html
"""

import math
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector


def color(hex_value):
    channels = [int(hex_value[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return tuple(c / 12.92 if c <= .04045 else ((c + .055) / 1.055) ** 2.4 for c in channels) + (1,)


def finish(name, hex_value, metal=0, rough=.42):
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = color(hex_value)
    mat.use_nodes = True
    shader = mat.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = mat.diffuse_color
    shader.inputs["Roughness"].default_value = rough
    shader.inputs["Metallic"].default_value = metal
    return mat


def empty(name, where=(0, 0, 0), parent=None):
    obj = bpy.data.objects.new(name, None)
    bpy.context.collection.objects.link(obj)
    obj.parent = parent
    obj.location = xyz(where)
    return obj


def xyz(p):
    x, y, z = p
    return x, -z, y


class Mesh:
    def __init__(self):
        self.points = []
        self.faces = []

    def patch(self, function, columns=16, rows=8):
        start = len(self.points)
        stride = columns + 1
        self.points.extend(function(i / columns, j / rows) for j in range(rows + 1)
                           for i in range(columns + 1))
        for j in range(rows):
            for i in range(columns):
                a = start + j * stride + i
                self.faces.append((a, a + 1, a + 1 + stride, a + stride))

    def object(self, name, mat, parent, smooth=True, outward=None):
        if not self.faces:
            return None
        data = bpy.data.meshes.new(name)
        data.from_pydata([xyz(p) for p in self.points], [], self.faces)
        data.update()
        bm = bmesh.new()
        bm.from_mesh(data)
        bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=.00003)
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
        if outward:
            reverse = [face for face in bm.faces if face.normal.dot(Vector(xyz(outward))) < 0]
            bmesh.ops.reverse_faces(bm, faces=reverse)
        bm.to_mesh(data)
        bm.free()
        obj = bpy.data.objects.new(name, data)
        bpy.context.collection.objects.link(obj)
        data.materials.append(mat)
        for face in data.polygons:
            face.use_smooth = smooth
        obj.parent = parent
        return obj


def select(obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def bevel(obj, width, segments=3):
    mod = obj.modifiers.new("Panel radius", "BEVEL")
    mod.width = width
    mod.segments = segments
    mod.harden_normals = True


def box(name, where, size, material, parent, radius=.025, segments=3):
    bpy.ops.mesh.primitive_cube_add(size=1, location=xyz(where))
    obj = bpy.context.object
    obj.name = name
    obj.parent = parent
    obj.scale = xyz(size)
    obj.scale.y = abs(obj.scale.y)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.data.materials.append(material)
    if radius > 0:
        bevel(obj, radius, segments)
        if segments > 3:
            for face in obj.data.polygons:
                face.use_smooth = True
        normals = obj.modifiers.new("Panel normals", "WEIGHTED_NORMAL")
        normals.keep_sharp = True
    return obj


def tube(name, start, end, radius, material, parent, segments=12, second_radius=None):
    direction = Vector(xyz(end)) - Vector(xyz(start))
    length = direction.length
    middle = (Vector(xyz(end)) + Vector(xyz(start))) * .5
    bpy.ops.mesh.primitive_cone_add(vertices=segments, radius1=radius,
                                   radius2=radius if second_radius is None else second_radius,
                                   depth=length, location=middle)
    obj = bpy.context.object
    obj.name = name
    obj.parent = parent
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = direction.to_track_quat("Z", "Y")
    obj.data.materials.append(material)
    for face in obj.data.polygons:
        face.use_smooth = len(face.vertices) == 4
    return obj


def lerp(a, b, t):
    return a + (b - a) * t


def spline(keys, value):
    """Monotonic cubic interpolation keeps panel curvature within the measured sections."""
    for i, (hi, right) in enumerate(keys[1:]):
        lo, left = keys[i]
        if value > hi and i < len(keys) - 2:
            continue
        secant = (right - left) / (hi - lo)
        dl = secant if i == 0 else (left - keys[i - 1][1]) / (lo - keys[i - 1][0])
        dr = secant if i == len(keys) - 2 else (keys[i + 2][1] - right) / (keys[i + 2][0] - hi)
        m0 = 0 if secant * dl <= 0 else 2 * dl * secant / (dl + secant) * (hi - lo)
        m1 = 0 if secant * dr <= 0 else 2 * dr * secant / (dr + secant) * (hi - lo)
        t = min(1, max(0, (value - lo) / (hi - lo)))
        return left + t * (m0 + t * (3 * (right - left) - 2 * m0 - m1
                                     + t * (2 * (left - right) + m0 + m1)))
    raise ValueError("Empty profile")


class Shell:
    def __init__(self, sections, front_radius, rear_radius, origin):
        self.sections = sections
        self.keys = [list(zip(sections, v)) for v in zip(*sections.values())]
        self.radii = (front_radius, rear_radius)
        self.origin = origin

    def profile(self, y):
        return tuple(spline(k, y) for k in self.keys)

    def side(self, z, y, sign, offset):
        half, front, rear = self.profile(y)
        end = 0 if z < 0 else 1
        rx, rz = self.radii[end]
        distance = z - front if end == 0 else rear - z
        d = min(1, max(0, 1 - distance / rz))
        x = half - rx * (1 - math.sqrt(1 - d * d))
        return sign * (x + offset), y - self.origin, z

    def face(self, x, y, back, offset):
        half, front, rear = self.profile(y)
        rx, rz = self.radii[back]
        d = min(1, max(0, (abs(x) - half + rx) / rx))
        corner = rz * (1 - math.sqrt(1 - d * d))
        return x, y - self.origin, rear - corner + offset if back else front + corner - offset

    def body(self, mat, parent):
        ring = []
        # Half-profile goes from the front centreline to the rear centreline.
        for j in range(9):
            ring.append((0, j / 8))
        for j in range(1, 13):
            ring.append((1, j / 12))
        for j in range(1, 33):
            ring.append((2, j / 32))
        for j in range(1, 13):
            ring.append((3, j / 12))
        for j in range(1, 9):
            ring.append((4, j / 8))
        mesh = Mesh()
        heights = list(self.sections)
        levels = [lerp(a, b, j / 4) for a, b in zip(heights, heights[1:]) for j in range(4)] + heights[-1:]
        for y in levels:
            half, front, rear = self.profile(y)
            fx, fz = self.radii[0]
            rx, rz = self.radii[1]
            for region, t in ring:
                angle = t * math.pi / 2
                if region == 0:
                    x, z = t * (half - fx), front
                elif region == 1:
                    x, z = half - fx + fx * math.sin(angle), front + fz * (1 - math.cos(angle))
                elif region == 2:
                    x, z = half, lerp(front + fz, rear - rz, t)
                elif region == 3:
                    x, z = half - rx + rx * math.cos(angle), rear - rz * (1 - math.sin(angle))
                else:
                    x, z = (1 - t) * (half - rx), rear
                mesh.points.append((x, y - self.origin, z))
        stride = len(ring)
        for j in range(len(levels) - 1):
            for i in range(stride - 1):
                a = j * stride + i
                mesh.faces.append((a, a + stride, a + stride + 1, a + 1))
        mesh.faces.extend([tuple(reversed(range(stride))),
                           tuple(range(len(mesh.points) - stride, len(mesh.points)))])
        body = mesh.object("Body shell", mat, parent)
        mirror = body.modifiers.new("Symmetric shell", "MIRROR")
        mirror.use_clip = True
        smooth = body.modifiers.new("Rounded exterior", "SUBSURF")
        smooth.levels = smooth.render_levels = 1
        return body


class Exterior:
    def __init__(self, name, shell):
        self.shell = shell
        self.root = empty(name)
        self.panels = {}

    def face(self, material, back, low, high, bottom_width, top_width,
             x0=0, x1=0, offset=.018, roundness=.1):
        key = material, self.root, (0, 0, 1 if back else -1)
        mesh = self.panels.setdefault(key, Mesh())

        def surface(u, v):
            edge = min(1, min(v, 1 - v) / roundness)
            rounding = 1 - roundness * (1 - math.sqrt(1 - (1 - edge) ** 2))
            x = lerp(x0, x1, v) + (2 * u - 1) * lerp(bottom_width, top_width, v) * rounding
            return self.shell.face(x, lerp(low, high, v), back, offset)

        mesh.patch(surface, 22, 18)

    def side(self, material, sign, begin, end, low, high, offset=.014, radius=.045):
        key = material, self.root, (sign, 0, 0)
        mesh = self.panels.setdefault(key, Mesh())

        def surface(u, v):
            z = lerp(begin, end, u)
            a = low(u) if callable(low) else low
            b = high(u) if callable(high) else high
            y = lerp(a, b, v)
            inset = radius * (1 - math.sqrt(1 - max(0, 1 - min(v, 1 - v) * (b - a) / radius) ** 2))
            return self.shell.side(lerp(begin + inset, end - inset, u), y, sign, offset)

        mesh.patch(surface, max(6, math.ceil((end - begin) * 9)), 14)

    def lamp(self, name, material, x, y, back, radius, parent=None):
        sign = 1 if back else -1
        center = self.shell.face(x, y, back, .032)
        # Orient each lamp to the local bumper surface.
        wider = self.shell.face(x + .012, y, back, .032)
        dz = (wider[2] - center[2]) / .012
        direction = Vector((-sign * dz, 0, sign)).normalized() * .025
        end = tuple(v + d for v, d in zip(center, direction))
        return tube(name, center, end, radius, material, parent or self.root, segments=24)

    def line(self, name, material, positions, radius=.012, parent=None):
        curve = bpy.data.curves.new(name, "CURVE")
        curve.dimensions = "3D"
        curve.bevel_depth = radius
        curve.bevel_resolution = 2
        path = curve.splines.new("POLY")
        path.points.add(len(positions) - 1)
        for control, point in zip(path.points, positions):
            control.co = (*xyz(point), 1)
        obj = bpy.data.objects.new(name, curve)
        bpy.context.collection.objects.link(obj)
        obj.parent = parent or self.root
        curve.materials.append(material)

    def panels_to_meshes(self):
        for (mat, parent, direction), mesh in self.panels.items():
            mesh.object(mat.name, mat, parent, outward=direction)


def bogie(parent, axle_distance, gauge, radius, tire, rim, dark, girder):
    for sign in (-1, 1):
        box("Bogie frame", (0, radius + .05, sign * axle_distance / 2),
            (1.56, .26, 2.24), dark, parent, .07)
        for axle in (-.90, .90):
            z = sign * axle_distance / 2 + axle
            tube("Rail axle", (-.91, radius, z), (.91, radius, z), .088, girder, parent, 12)
            for side in (-1, 1):
                x = side * gauge / 2
                tube("Rail tyre", (x - .065, radius, z), (x + .065, radius, z), radius, tire, parent, 24)
                tube("Flange", (x - side * .056, radius, z), (x - side * .091, radius, z),
                     radius + .021, rim, parent, 24)


def nefaz():
    # 12.400 × 2.550 × 3.200 m and 275/70 R22.5 from the CNG brochure.
    # Axle longitudinal offset and track centre positions are estimated from the elevation.
    shell = Shell({
        .285: (1.205, -6.060, 6.05), .43: (1.255, -6.17, 6.17),
        .69: (1.275, -6.20, 6.20), 1.16: (1.275, -6.19, 6.19),
        1.36: (1.275, -6.185, 6.15), 2.18: (1.275, -6.095, 6.08),
        2.60: (1.265, -5.996, 6.028), 2.79: (1.21, -5.91, 5.99),
        2.90: (1.08, -5.81, 5.89), 2.95: (.83, -5.65, 5.76),
    }, (.265, .29), (.245, .28), .495)
    e = Exterior("NEFAZ 5299-40-57 CNG", shell)
    paint = finish("azure-paint", "25B8C6", .25, .31)
    black = finish("front-mask", "171D20", .16, .32)
    rubber = finish("tyre-rubber", "252527", 0, .86)
    satin = finish("trim-dark", "232A2B", .12, .52)
    glass = finish("passenger-glass", "293A42", 0, .12)
    screen = finish("windscreen-glass", "3B4D55", 0, .105)
    rim = finish("satin-alloy", "86898A", .63, .34)
    head = finish("low-front", "D6E4EB", .15, .16)
    rear = finish("red-rear", "A51926", .05, .18)
    brake = finish("red-brake", "F22E37", .06, .16)
    amber = finish("amber-indicator", "F09E2E", .11, .16)
    plate = finish("plate-white", "DCDFD9", 0, .52)
    body = shell.body(paint, e.root)
    doors = [(-5.40, -4.20), (-.95, .35), (4.38, 5.58)]
    for sign in (-1, 1):
        intervals = doors if sign == 1 else []
        previous = -5.68
        for start, end in [*intervals, (5.70, 5.70)]:
            if start - previous > .10:
                width = start - previous
                count = max(1, round(width / 1.52))
                for i in range(count):
                    a = lerp(previous, start, i / count)
                    b = lerp(previous, start, (i + 1) / count)
                    e.side(black, sign, a, b, 1.20, 2.66)
                    e.side(glass, sign, a + .036, b - .037, 1.29, 2.57, .025)
                    if b - a > 1.26:
                        e.side(satin, sign, a + .045, b - .045, 2.21, 2.244, .029, .01)
            if end > start:
                glazed_door(e, sign, start, end, .33, 2.64, black, glass, satin)
            previous = end
        for z in (-2.25, 1.05, 2.13, 3.37):
            points = [shell.side(z, y, sign, .013) for y in (.39, 1.14)]
            e.line("Service panel seam", satin, points, .0045)
        for z in (-4.2, -.44, 2.31, 5.52):
            point = shell.side(z, .78, sign, .036)
            box("Side marker", point, (.022, .044, .108), amber, e.root, .012)

    e.face(black, False, .68, 2.81, .93, 1.13, offset=.023, roundness=.13)
    e.face(screen, False, 1.28, 2.72, 1.13, 1.065, offset=.038, roundness=.10)
    e.face(black, False, 2.42, 2.70, .92, .93, offset=.051, roundness=.15)
    e.face(black, True, 1.60, 2.67, 1.05, 1.085, offset=.022, roundness=.11)
    e.face(glass, True, 1.68, 2.61, .85, .89, .14, .14, .039, .1)
    e.face(black, True, .65, .99, .75, .81, offset=.035, roundness=.19)
    for y in (.71, .76, .81, .86, .91):
        e.line("Engine grille bar", satin, [shell.face(x, y, True, .047) for x in (-.74, -.51, 0, .51, .74)], .012)
    for back in (False, True):
        x, y, z = shell.face(0, .53, back, .029)
        box("Registration recess", (x, y, z), (.42, .11, .035), plate, e.root, .016)
    brake_group = empty("BrakeLights", parent=e.root)
    for sign in (-1, 1):
        e.face(black, False, .63, 1.19, .13, .155, .99 * sign, 1.08 * sign, .052, .15)
        for y in (.75, .91, 1.075):
            x = sign * lerp(.982, 1.079, (y - .75) / .325)
            e.lamp("Round front lens", head, x, y, False, .061 if y < 1 else .043)
        indicator = empty("LeftIndicator" if sign == -1 else "RightIndicator", parent=e.root)
        e.lamp("Front direction lens", amber, sign * 1.079, 1.075, False, .052, indicator)
        for y, material in ((.71, rear), (.84, plate), (.97, amber), (1.10, rear)):
            e.lamp("Rear circular lens", material, sign * 1.106, y, True, .051)
        e.lamp("Rear direction lens", amber, sign * 1.106, .97, True, .056, indicator)
        e.lamp("Brake lens", brake, sign * 1.106, 1.10, True, .056, brake_group)
        e.line("Daytime lamp", head, [shell.face(sign * lerp(.87, .965, i / 12), lerp(.73, 1.14, i / 12),
                                                   False, .073) for i in range(13)], .014)
        mirror(e, sign, 2.16, -5.65, satin, black, rim)
        e.line("Wiper", satin, [shell.face(x * sign, y, False, .059)
                               for x, y in ((.82, 1.32), (.54, 1.43), (.16, 1.52))], .022)

    # Gas-cylinder fairing and the separate cab air conditioning unit.
    box("CNG fairing", (0, 3.046 - shell.origin, .65), (1.98, .308, 5.25), paint, e.root, .15, segments=10)
    for x in (-.68, .68):
        box("Fairing service joint", (x, 3.192 - shell.origin, .65), (.014, .009, 4.20), satin, e.root, .004)
    box("Cab ventilation", (0, 2.937 - shell.origin, -3.25), (1.60, .12, .98), paint, e.root, .056)
    for i, z in enumerate((-3.25, 2.59)):
        wheel_arch(body, e, z, shell.origin, .556, satin)
        for j, sign in enumerate((-1, 1)):
            road_wheel(i * 2 + j, z, sign, shell.origin, e.root, rubber, rim, satin)
    x, y, z = shell.face(0, 2.549, False, .063)
    empty("DestinationFront", (x, y, z), e.root)
    e.panels_to_meshes()
    return e.root, body


def glazed_door(e, sign, start, end, low, high, rubber, glass, trim, split=True):
    e.side(rubber, sign, start, end, low, high, .022)
    center = (start + end) / 2
    leaves = ((start + .039, center - .022), (center + .022, end - .039)) if split else ((start + .039, end - .039),)
    for left, right in leaves:
        e.side(glass, sign, left, right, low + .18, high - .073, .034, .065)
        e.side(trim, sign, left, right, low + .065, low + .145, .034, .02)
    e.side(trim, sign, start + .027, end - .027, low, low + .042, .046, .016)


def mirror(e, sign, height, z, arm, cover, glass):
    origin = e.shell.origin
    tune = sign * 1.36
    tube("Mirror arm", (sign * 1.20, height + .33 - origin, z + .01),
         (tune + sign * .095, height + .30 - origin, z - .24), .023, arm, e.root)
    box("Mirror pod", (tune + sign * .095, height + .06 - origin, z - .24),
        (.17, .50, .137), cover, e.root, .065)
    box("Mirror glass", (tune + sign * .095, height + .06 - origin, z - .164),
        (.112, .41, .016), glass, e.root, .007)


def wheel_arch(body, e, z, origin, radius, dark):
    # The hidden back of the arch is separate from the painted outside panel.
    for sign in (-1, 1):
        cutter = tube("Wheel aperture", (sign * .73, .477 - origin, z),
                      (sign * 1.53, .477 - origin, z), radius, dark, e.root, segments=40)
        mod = body.modifiers.new("Wheel aperture", "BOOLEAN")
        mod.operation = "DIFFERENCE"
        mod.solver = "EXACT"
        mod.object = cutter
        cutter.hide_render = True
        cutter.hide_set(True)
        cutter["export_cutter"] = True
        e.line("Wheel arch edge", dark,
               [(sign * 1.273, .477 - origin + radius * math.sin(t * math.pi / 36),
                 z + radius * math.cos(t * math.pi / 36)) for t in range(37)], .011)


def road_wheel(index, z, sign, origin, root, rubber, rim, dark):
    wheel = empty(f"Wheel{index}", (sign * 1.044, .477 - origin, z), root)
    tyre = tube("Tyre", (-.136, 0, 0), (.136, 0, 0), .477, rubber, wheel, segments=40)
    bevel(tyre, .032, 4)
    if index >= 2:
        twin = tube("Inner tyre", (-sign * .409, 0, 0), (-sign * .153, 0, 0), .477, rubber, wheel, segments=32)
        bevel(twin, .022, 3)
    tube("Rim lip", (sign * .121, 0, 0), (sign * .141, 0, 0), .301, rim, wheel, segments=36)
    tube("Hub inset", (sign * .142, 0, 0), (sign * .150, 0, 0), .256, dark, wheel, segments=36)
    tube("Hub cover", (sign * .150, 0, 0), (sign * .208, 0, 0), .128, rim, wheel, segments=24)
    for i in range(8):
        a = i * math.tau / 8
        y, z0 = math.cos(a) * .176, math.sin(a) * .176
        tube("Wheel stud", (sign * .152, y, z0), (sign * .167, y, z0), .023, rim, wheel, segments=8)


def lvyonok():
    # The outline is the Petersburg 71-911EM, with the early 0303 cab mask.
    # Door positions and the 7.5 m bogie spacing are read from the side elevation.
    # The cab surface sections are reconstructed from the Petersburg photographs.
    shell = Shell({
        .30: (1.13, -8.00, 7.98), .42: (1.205, -8.21, 8.13),
        .64: (1.245, -8.35, 8.30), .88: (1.25, -8.347, 8.35),
        1.16: (1.25, -8.28, 8.31), 1.70: (1.25, -8.12, 8.18),
        2.32: (1.25, -7.94, 8.00), 2.66: (1.235, -7.80, 7.91),
        2.89: (1.205, -7.67, 7.83), 3.17: (1.10, -7.47, 7.58),
        3.38: (.92, -7.23, 7.24), 3.45: (.68, -7.07, 7.08),
    }, (.48, .91), (.46, .71), 0)
    e = Exterior("71-911EM Lvyonok SPb", shell)
    red = finish("tram-red-paint", "C22538", .25, .31)
    ivory = finish("tram-ivory-paint", "E4E5DF", .25, .31)
    black = finish("tram-mask", "181C20", .16, .40)
    rubber = finish("gasket-rubber", "171D20", 0, .86)
    glass = finish("side-glass", "31414A", 0, .13)
    screen = finish("windscreen-glass", "40515D", 0, .11)
    metal = finish("steel-bogie", "62676B", .66, .35)
    head = finish("led-front", "EAEDF7", .12, .16)
    tail = finish("led-rear", "B62636", .12, .18)
    body = shell.body(red, e.root)
    doors = [(-6.46, -5.42), (-2.17, -.69), (.60, 2.08), (5.37, 6.38)]
    for sign in (-1, 1):
        end_z = 7.34
        previous = -6.73
        for start, end in [*(doors if sign == 1 else []), (end_z, end_z)]:
            if start - previous > .11:
                n = max(1, round((start - previous) / 1.57))
                for i in range(n):
                    a = lerp(previous, start, i / n)
                    b = lerp(previous, start, (i + 1) / n)
                    e.side(black, sign, a, b, .99, 2.88)
                    if b - a > .24:
                        e.side(glass, sign, a + .052, b - .051, 1.16, 2.61, .026, .085)
            if end > start:
                e.side(black, sign, start, end, 2.62, 2.88)
                glazed_door(e, sign, start, end, .357, 2.67, rubber, glass, black, split=end - start > 1.2)
                for z in (start + .071, end - .071):
                    e.line("Door edge", metal, [shell.side(z, y, sign, .054) for y in (.41, 2.58)], .011)
            previous = end
        # Petersburg livery sweeps below the cabin windows and across the roof shoulder.
        e.side(ivory, sign, -7.56, -6.50, .49, lambda t: lerp(.57, 1.06, t), .013)
        spans = [(-5.40, -2.19), (-.67, .58), (2.10, 5.35), (6.40, 6.95)] if sign == 1 else [(-6.50, 6.95)]
        for start, end in spans:
            e.side(ivory, sign, start, end, .72, 1.04, .013)
        for start, end in ((-6.72, -4.48), (4.80, 7.16)):
            e.side(ivory, sign, start, end, 2.91, lambda t: 2.94 + .245 * math.sin(t * math.pi), .016)
        e.side(black, sign, -8.04, -6.72, lambda t: lerp(.75, 1.02, t),
               lambda t: 1.10 + 1.80 * math.sin(t * math.pi / 2), .020, .07)
        e.side(screen, sign, -7.89, -6.78, lambda t: lerp(.91, 1.21, t),
               lambda t: 1.16 + 1.47 * math.sin(t * math.pi / 2), .043, .07)
        e.side(black, sign, 6.95, 8.00, 1.02, lambda t: 2.87 - 1.58 * t * t, .023, .06)
        e.side(glass, sign, 7.04, 7.94, 1.15, lambda t: 2.72 - 1.36 * t * t, .044, .07)
        e.side(ivory, sign, 6.96, 7.75, .74, lambda t: lerp(.75, 1.09, t), .016)
        mirror(e, sign, 1.69, -7.59, black, black, metal)

    e.face(black, False, .72, 3.30, .65, .93, offset=.026, roundness=.11)
    e.face(screen, False, 1.02, 3.19, .61, .88, offset=.044, roundness=.09)
    e.face(black, False, 2.45, 2.78, .694, .71, offset=.065, roundness=.11)
    e.face(ivory, False, .40, .72, .64, .75, offset=.051, roundness=.14)
    e.face(black, True, .83, 3.32, .55, .91, offset=.034, roundness=.1)
    e.face(screen, True, 1.11, 3.22, .49, .85, offset=.048, roundness=.1)
    e.face(ivory, True, .40, .79, .58, .54, offset=.049, roundness=.16)
    for sign in (-1, 1):
        for x, y in ((.52, .87), (.39, .79)):
            e.lamp("Recessed tram headlight", head, sign * x, y, False, .064)
        for x, y in ((.47, 1.04), (.30, .94)):
            e.lamp("Rear marker", tail, sign * x, y, True, .060)
    e.line("Single windscreen wiper", black, [shell.face(x, y, False, .063)
                                             for x, y in ((.17, 1.10), (.18, 1.59), (.30, 2.00))], .021)
    box("Rear roof ventilation", (0, 3.43, 3.85), (1.57, .17, 2.74), ivory, e.root, .083)
    for j in range(11):
        box("Roof vent fin", (0, 3.517, 2.93 + j * .173), (1.22, .014, .026), black, e.root, .006)
    box("Pantograph base", (0, 3.48, -1.80), (1.11, .16, 1.21), black, e.root, .072)
    for s in (-1, 1):
        tube("Pantograph lower arm", (.23 * s, 3.54, -2.13), (.23 * s, 4.20, -.98), .051,
             red, e.root)
        tube("Pantograph upper arm", (.20 * s, 4.20, -.98), (.39 * s, 5.035, -1.73), .036,
             red, e.root)
        tube("Collector linkage", (.16 * s, 3.57, -1.58), (.29 * s, 5.012, -1.55), .016,
             metal, e.root)
    for z in (-1.77, -1.46):
        e.line("Collector contact strip", black,
               [(-.84, 5.037, z), (-.65, 5.118, z), (.65, 5.118, z), (.84, 5.037, z)], .025)
    bogie(e.root, 7.50, 1.524, .31, metal, metal, black, metal)
    x, y, z = shell.face(0, 2.603, False, .083)
    empty("DestinationFront", (x, y, z), e.root)
    e.panels_to_meshes()
    return e.root, body


def build(model, name, assets, masters):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    root, shell = model()
    bpy.context.view_layer.update()
    bpy.ops.wm.save_as_mainfile(filepath=str(masters / (name + ".blend")))
    # Evaluate mirror, smoothing and apertures before stripping the construction cutters.
    select(shell)
    for modifier in list(shell.modifiers):
        bpy.ops.object.modifier_apply(modifier=modifier.name)
    for obj in list(bpy.data.objects):
        if obj.get("export_cutter"):
            bpy.data.objects.remove(obj, do_unlink=True)
    bpy.ops.export_scene.gltf(filepath=str(assets / (name + ".glb")), export_format="GLB",
                              export_apply=True, export_yup=True, export_animations=False,
                              export_cameras=False, export_lights=False)
    print(f"{root.name}: {sum(len(o.data.polygons) for o in bpy.data.objects if o.type == 'MESH')} mesh faces")


if __name__ == "__main__":
    assets, masters = [Path(p).resolve() for p in sys.argv[sys.argv.index("--") + 1:]]
    for folder in (assets, masters):
        folder.mkdir(parents=True, exist_ok=True)
    build(nefaz, "nefaz-5299-40-57", assets, masters)
    build(lvyonok, "lvyonok-71-911em", assets, masters)

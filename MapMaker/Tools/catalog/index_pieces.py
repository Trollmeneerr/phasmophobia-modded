"""Finds the pieces of a scene: the highest objects that are one thing."""
import re

import numpy as np

# Whole branches that are not of the house: gear, the truck, the ghost, menus, far scenery, joined meshes.
SKIP = re.compile(r'ObjectPooler|Truck(?!s? toy)|^_?Controllers|GhostController|Cursed Possessions|_Spawners|Spawners$|^_?Keys$|Fuse ?box|^CCTV|^_CCTV|Small Map|'
                  r'Meshcombine|MeshCombine|Slenderman|Billboard|^---LIGHT|^---PLACE|vr_male|vr_female|hand (left|right)|Door handle hands|^Hands?$|'
                  r'Player|Ghost ?Orb|^Canvas|^Cell \(|Skybox|Terrain$|_Background|^Magnets$|Distribution_Board|Weather|FX$|^VFX|Map ?board', re.I)
# Scripts whose object is never a thing to place, with everything under it.
SKIP_SCRIPTS = {'FuseBox', 'CCTV', 'ObjectPooler', 'GhostController', 'CursedItemsController', 'Key', 'ItemSpawner', 'Equipment', 'Player',
                'DNAEvidence', 'Truck', 'WindZone', 'ExitLevel', 'MeshCombiner', 'RandomObjectSpawn', 'CanvasRenderer'}
# Only their parts can be things: a room, a hiding place, a door in its frame.
THROUGH = {'LevelRoom', 'BlockedZone', 'ClosetZone', 'ShadowCullingController', 'CornManager', 'WeatherObject'}
# House structure and doors: never a thing itself.
WALLS = re.compile(r'^\W*wall(?![ _-]?(clock|cabinet|lamp|light|shel|pic|art|hook|holder|unit|stand|mirror|organ|sconce))|(interior|exterior|inside|outside|corner|half|straight|window(ed)?|brick|back|front|side|retaining|gym|chimney|chemistry)[_ -]?walls?\b|'
                   r'[_ -]walls?([_ -]|\d|$)|floor(?![ _]?(lamp|light|board pile|standing))|ceiling(?!.*(fan|light|lamp|vent|rose))|celling(\.\d+)?$|interior(floor|wall|ceiling|celling|door)|'
                   r'\broof|^plane\b|^cubes?\b(?! ?box)|^quad\b|terrain|\bground\b|groound|foundation|skirting|skirt(ing)?\b|baseboard|\bcurb|kerb|tarmac|road(?!block|cone| ?sign)|gable|dormer|facia|gutter|'
                   r'^pb_|probuilder|^mesh_|polysurface|blocker|shadow|light ?(block|beam)|occlu|collider|trigger|sensor|walkway|pavement|sidewalk|driveway|decal|puddle|navmesh|helper|'
                   r'perimeter|structure|cornice|coving|crown|wainscot|\bdirt\b|leak|stain\b|cobweb|spider ?web|wallpaper|plaster corner|tarp blocking|fog|carpark|flashing|exterior-mesh|'
                   r'^combined|merged|^house\d|background|distant|^hill|meadow_hill|foliage_|asylum-(?!clock)|lighthouse-(exterior|dome|base|\d|central|spiral|mill|porch|entry-house-win)|insulation|joist|^\W*$', re.I)
DOORS = {'Door', 'HingeDoor'}
DOOR = re.compile(r'(?<!in)(?<!out)door(?!mat| ?mat|[ -]?bell|[ _-]?stop|step)', re.I)
# Only holds the model of the thing above it.
WRAPPER = re.compile(r'^(mesh ?manager|lod ?_?\d\w*|mesh|model|gfx|visuals?|painting|glass|legs?_+\d|leg_support.*|on|off|parent|pivot|base|cover|shape|switch(_mesh)?|baseplate|string|lid|top|bottom|handle)(\.\d+|\s*\(\d+\)|\(Clone\))*$', re.I)
FOLDER = re.compile(r'^_|^(ROOM|AREA|ZONE)|_(ROOM|AREA|ZONE)$|STRUCTURE|^row_\d|^lodgroup|^cell[ _]|^gameobject|^(blocked|hiding|off|on)\b|'
                    r'^(static|props?|large ?props|lighting|lights|gameplay|structure|decor\w*|furniture|windows|foliage|bathroom|kitchen|bedroom|living ?room|dining ?room|office|garage|'
                    r'books|cushions|benches|boxes|fences|rocks|trees|plants|clutter|misc|objects|items|decals|switches|doors?|doorways|interior|exterior)( ?\(\d+\)|\.\d+)*$', re.I)
# In a folder of structure only these are worth placing.
PARTS = re.compile(r'window|beam|pillar|pilar|column|stair|banister|bannister|rail|radiator|pipe|fireplace|vent|fence|blind|shutter|arch|gate|post|hatch|chimney|steps?\b|balcony|porch|veranda|trellis|curtain|light|lamp|shelf|counter|cabinet|sink', re.I)
WALLED = re.compile(r'_STRUCTURE$|structural|\w+ structure$|^walls\b|^ceilings?$|^floors?$', re.I)


class Pieces:
    def __init__(self, scene):
        self.s = s = scene
        self.count, self.found, self.loose = {}, [], set()
        for root in s.roots:
            self.number(root)
        for root in s.roots:
            self.look(root, False)

    def number(self, go):
        """How many renderers with something to see are in it, when it and its parts are switched on as they are."""
        s = self.s
        n = sum(s.visible(r) for r in s.of.get(go, []))
        for c in s.down[go]:
            below = self.number(c)
            if s.objects[c]['on']:
                n += below
        self.count[go] = n
        return n

    def scripts(self, go):
        return set(self.s.parts(go))

    def renderers(self, go):
        """The renderers that show when a copy of only this object is made. Things that can be picked up have left it by then."""
        s, out = self.s, []

        def add(g, top):
            if not top and (not s.objects[g]['on'] or 'Prop' in s.parts(g) or SKIP.search(s.name(g))):
                return
            out.extend(r for r in s.of.get(g, []) if s.visible(r))
            for c in s.down[g]:
                add(c, False)
        add(go, True)
        return out

    def box(self, go):
        points = [self.s.shape(r)[0] for r in self.renderers(go)]
        points = [p for p in points if len(p)]
        if not points:
            return None
        points = np.concatenate(points)
        return points.min(0), points.max(0)

    def look(self, go, walled):
        s = self.s
        name, scripts = s.name(go), self.scripts(go)
        if SKIP.search(name) or scripts & SKIP_SCRIPTS or 'RectTransform' in scripts:
            return
        if self.is_thing(go, name, scripts, walled):
            self.found.append(go)
            for below in s.below(go):  # what can be picked up is a thing of its own
                if below != go and 'Prop' in self.scripts(below) and self.count[below]:
                    self.found.append(below)
            return
        walled = walled or bool(WALLED.search(name))
        bad = WALLS.search(name) or DOOR.search(name) or scripts & DOORS
        for c in s.down[go]:
            if not (bad and WRAPPER.search(s.name(c))):
                self.look(c, walled)

    def is_thing(self, go, name, scripts, walled):
        s = self.s
        if not self.count[go] or scripts & THROUGH or scripts & DOORS or WRAPPER.search(name):
            return False
        own = any(s.visible(r) for r in s.of.get(go, []))
        if 'Prop' not in scripts and (WALLS.search(name) or DOOR.search(name) or walled and not PARTS.search(name)):
            return False
        if name.startswith('Row_') or FOLDER.search(name) and not own and not scripts & {'LODGroup', 'Prop'}:
            return False
        if any(set(s.parts(b)) & (THROUGH - {'WeatherObject'}) for b in s.below(go) if b != go):
            return False
        if own or scripts & {'LODGroup', 'Prop', 'LightSource', 'LightSwitch', 'Painting', 'Rigidbody', 'PhotonView'}:
            return True
        # Only a holder. A folder stands at the zero point of its parent; a made thing has its own place, near what is seen of it.
        t = s.places[s.place[go]]
        children = [c for c in s.down[go] if self.count[c] and s.objects[c]['on']]
        box = self.box(go)
        if box is None or not children:
            return False
        size = box[1] - box[0]
        if max(size) > 8:
            return False
        at = s.world(go)[:3, 3]
        gap = np.linalg.norm(np.maximum(np.maximum(box[0] - at, at - box[1]), 0))
        if np.allclose(t['p'], 0, atol=1e-4) and len(children) > 1:
            return False
        return gap < 0.3 + 0.3 * max(size)

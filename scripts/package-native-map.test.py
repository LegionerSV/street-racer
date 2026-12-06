import io
from pathlib import Path
import runpy
import unittest


PACKER = runpy.run_path(str(Path(__file__).with_name("package-native-map.py")))


class NativeSidewalkLayerTest(unittest.TestCase):
    def test_retains_complete_lines_on_both_sides_of_a_tile_boundary(self):
        osm = io.BytesIO(b'''<osm version="0.6">
            <node id="1" lat="60" lon="30.333"/>
            <node id="2" lat="60" lon="30.344"/>
            <node id="3" lat="60" lon="30.35"/>
            <way id="4"><nd ref="1"/><nd ref="2"/><nd ref="3"/>
                <tag k="highway" v="footway"/><tag k="footway" v="sidewalk"/>
                <tag k="width" v="2.5"/><tag k="surface" v="paving_stones"/></way>
            <way id="5"><nd ref="1"/><nd ref="2"/>
                <tag k="highway" v="footway"/><tag k="footway" v="crossing"/></way>
            <way id="6"><nd ref="1"/><nd ref="999"/>
                <tag k="highway" v="footway"/><tag k="footway" v="sidewalk"/></way>
            <way id="7"><nd ref="2"/><nd ref="3"/>
                <tag k="highway" v="footway"/><tag k="footway" v="sidewalk"/>
                <tag k="layer" v="-1"/></way>
            </osm>''')
        x, y = PACKER["tile_at"](60, 30.333)
        x1, _ = PACKER["tile_at"](60, 30.344)
        tiles = {f"15/{column}/{y}.tile.json.br" for column in (x, x1)}

        layers, count = PACKER["index_sidewalks"](osm, tiles)

        self.assertNotEqual(x, x1)
        self.assertEqual(count, 1)
        self.assertEqual(set(layers), {f"sidewalks/15/{column}/{y}.json" for column in (x, x1)})
        for lines in layers.values():
            self.assertEqual(lines, [{"id": 4, "points": [[60, 30.333], [60, 30.344], [60, 30.35]],
                                      "tags": {"surface": "paving_stones", "width": "2.5"}}])


if __name__ == "__main__":
    unittest.main()

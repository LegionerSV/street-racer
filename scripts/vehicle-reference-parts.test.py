import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from PIL import Image, ImageDraw


ROOT = Path(__file__).resolve().parents[1]


class ReferenceThresholdTest(unittest.TestCase):
    def run_case(self, head_width, glass_width, wing_status, tail_width=None, wing_reason=None,
                 silhouette_width=None, require_complete=False, render_provenance=None, competing_masks=False,
                 silhouette_threshold=None):
        with tempfile.TemporaryDirectory(prefix='reference-gate-', dir=ROOT / 'work') as folder:
            directory = Path(folder)
            image = Image.new('RGB', (100, 100))
            image.save(directory / 'sample-ref.png')
            frame = Image.new('RGB', image.size)
            draw = ImageDraw.Draw(frame)
            draw.rectangle((0, 0, head_width - 1, 9), fill='#ffff00')
            draw.rectangle((30, 0, 30 + glass_width - 1, 9), fill='#ff00ff')
            if tail_width is not None:
                draw.rectangle((0, 20, tail_width - 1, 29), fill='#ff0000')
            frame.save(directory / 'sample-test-parts.png')
            annotations = {'sample': {
                'headlights': {'status': 'traced', 'polygons': [[[0, 0], [9, 0], [9, 9], [0, 9]]]},
                'glass': {'status': 'traced', 'polygons': [[[30, 0], [39, 0], [39, 9], [30, 9]]]},
                'wing': {'status': wing_status},
                'taillights': {'status': 'hidden'},
            }}
            if competing_masks:
                annotations['sample']['glass']['polygons'] = annotations['sample']['headlights']['polygons']
            if wing_reason is not None:
                annotations['sample']['wing']['reason'] = wing_reason
            if tail_width is not None:
                annotations['sample']['taillights'] = {
                    'status': 'traced', 'polygons': [[[0, 20], [9, 20], [9, 29], [0, 29]]],
                }
            if silhouette_width is not None:
                annotations['sample']['silhouette'] = {
                    'status': 'traced', 'polygons': [[[0, 0], [9, 0], [9, 9], [0, 9]]],
                }
                mask = Image.new('L', image.size)
                ImageDraw.Draw(mask).rectangle((0, 0, silhouette_width - 1, 9), fill=255)
                mask.save(directory / 'sample-test-mask.png')
            (directory / 'parts.json').write_text(json.dumps(annotations), encoding='utf-8')
            options = ['--require-complete'] if require_complete else []
            if silhouette_threshold is not None:
                options.extend(['--silhouette-threshold', str(silhouette_threshold)])
            if require_complete:
                camera_file = directory / 'reference-cameras.json'
                camera_file.write_text(json.dumps({'sample': {'file': 'sample.glb', 'frame': [100, 100]}}), encoding='utf-8')
            if render_provenance:
                def digest(path):
                    return hashlib.sha256(path.read_bytes()).hexdigest()

                options.append('--verify-render')
                model_file = directory / 'sample.glb'
                model_file.write_bytes(b'model')
                image.save(directory / 'sample-test.png')
                frames = []
                for pass_name, suffix in [('beauty', ''), ('parts', '-parts'), ('mask', '-mask')]:
                    path = directory / f'sample-test{suffix}.png'
                    frames.append({'photo': 'sample', 'pass': pass_name, 'path': str(path),
                                   'width': 100, 'height': 100, 'sha256': digest(path)})
                render_info = {'engine': {'string': 'test'}, 'inputs_stable': True,
                               'camera_sha256': digest(camera_file), 'models': {str(model_file): digest(model_file)},
                               'frames': frames}
                (directory / 'test-render-info.json').write_text(json.dumps(render_info), encoding='utf-8')
                if render_provenance == 'changed_frame':
                    frame.putpixel((0, 0), (0, 0, 0))
                    frame.save(directory / 'sample-test-parts.png')
                if render_provenance == 'changed_glb':
                    model_file.write_bytes(b'changed')
            result = subprocess.run([sys.executable, str(ROOT / 'scripts/vehicle-reference-parts.py'),
                                     '--directory', str(directory), '--version', 'test', *options],
                                    capture_output=True, text=True, check=False)
            if render_provenance in ('changed_frame', 'changed_glb'):
                self.assertEqual(result.returncode, 2, result.stderr)
                return result.returncode, result.stderr
            self.assertIn(result.returncode, (0, 1), result.stderr)
            return result.returncode, json.loads(result.stdout)

    def test_default_requires_ninety_percent_for_all_categories(self):
        code, report = self.run_case(9, 9, 'hidden', tail_width=9)
        self.assertEqual(code, 0)
        self.assertEqual(report['threshold'], 90)
        self.assertEqual(report['headlight_threshold'], 90)
        self.assertEqual(report['photos']['sample']['headlights']['status'], 'pass')
        self.assertEqual(report['photos']['sample']['glass']['status'], 'pass')
        self.assertEqual(report['photos']['sample']['taillights']['status'], 'pass')

    def test_each_visible_category_must_pass_individually(self):
        for head, glass, tail, failed in [(8, 10, 10, 'headlights'), (10, 8, 10, 'glass'), (10, 10, 8, 'taillights')]:
            with self.subTest(category=failed):
                code, report = self.run_case(head, glass, 'hidden', tail_width=tail)
                self.assertEqual(code, 1)
                self.assertEqual(report['photos']['sample'][failed]['status'], 'fail')

    def test_unmeasured_part_prevents_acceptance(self):
        code, report = self.run_case(9, 10, 'untraced')
        self.assertEqual(code, 1)
        self.assertEqual(report['photos']['sample']['wing']['status'], 'unmeasured')

    def test_hidden_part_is_not_counted_as_a_successful_measurement(self):
        code, report = self.run_case(9, 10, 'hidden')
        self.assertEqual(code, 0)
        self.assertEqual(report['photos']['sample']['wing']['status'], 'hidden')
        self.assertIsNone(report['photos']['sample']['wing']['similarity'])

    def test_headlights_also_need_ninety_percent(self):
        code, report = self.run_case(8, 10, 'hidden')
        self.assertEqual(code, 1)
        self.assertEqual(report['photos']['sample']['headlights']['status'], 'fail')
        self.assertEqual(report['photos']['sample']['headlights']['threshold'], 90)

    def test_silhouette_uses_the_rendered_mask_and_its_own_threshold(self):
        for width, status in [(8, 'fail'), (9, 'pass')]:
            with self.subTest(width=width):
                code, report = self.run_case(10, 10, 'hidden', silhouette_width=width, require_complete=True)
                self.assertEqual(code, int(status == 'fail'))
                self.assertEqual(report['photos']['sample']['silhouette']['status'], status)
                self.assertEqual(report['photos']['sample']['silhouette']['similarity'], width * 10)

    def test_complete_gate_requires_a_silhouette_measurement(self):
        code, report = self.run_case(10, 10, 'hidden', require_complete=True)
        self.assertEqual(code, 1)
        self.assertEqual(report['photos']['sample']['silhouette']['status'], 'unmeasured')

    def test_silhouette_can_require_ninety_five_with_details_at_ninety(self):
        for width, expected in [(9, 'fail'), (10, 'pass')]:
            with self.subTest(width=width):
                code, report = self.run_case(9, 9, 'hidden', tail_width=9, silhouette_width=width,
                                             silhouette_threshold=95, require_complete=True)
                self.assertEqual(code, int(expected == 'fail'))
                self.assertEqual(report['silhouette_threshold'], 95)
                parts = report['photos']['sample']
                self.assertEqual(parts['silhouette']['status'], expected)
                for role in ('glass', 'headlights', 'taillights'):
                    self.assertEqual(parts[role]['status'], 'pass')
                    self.assertEqual(parts[role]['threshold'], 90)

    def test_complete_gate_reports_exclusive_mask_overlap_that_prevents_acceptance(self):
        code, report = self.run_case(10, 10, 'hidden', silhouette_width=10,
                                     require_complete=True, competing_masks=True)
        self.assertEqual(code, 1)
        self.assertEqual(report['reference_conflicts'], [{
            'photo': 'sample', 'roles': ['headlights', 'glass'], 'overlap_pixels': 100,
            'allowed_missing_pixels': 20.0,
        }])

    def test_render_provenance_accepts_recorded_glb_and_frames(self):
        code, report = self.run_case(10, 10, 'hidden', silhouette_width=10,
                                     require_complete=True, render_provenance='valid')
        self.assertEqual(code, 0)
        self.assertEqual(report['render_manifest']['engine'], 'test')

    def test_render_provenance_rejects_changed_glb_or_frame(self):
        for altered in ('changed_glb', 'changed_frame'):
            with self.subTest(altered=altered):
                _, error = self.run_case(10, 10, 'hidden', silhouette_width=10,
                                         require_complete=True, render_provenance=altered)
                self.assertIn('SHA-256', error)

    def test_explicit_variant_exclusion_keeps_reason_and_has_no_percentage(self):
        reason = 'Пользователь выбрал спойлер белого автомобиля; на синем другой вариант.'
        code, report = self.run_case(9, 10, 'excluded', wing_reason=reason)
        self.assertEqual(code, 0)
        self.assertEqual(report['photos']['sample']['wing'], {
            'status': 'excluded', 'reason': reason, 'similarity': None, 'error': None,
        })

    def test_exclusion_without_reason_prevents_acceptance(self):
        for reason in [None, '', '  ']:
            with self.subTest(reason=reason):
                code, report = self.run_case(9, 10, 'excluded', wing_reason=reason)
                self.assertEqual(code, 1)
                self.assertEqual(report['photos']['sample']['wing']['status'], 'unmeasured')


if __name__ == '__main__':
    unittest.main()

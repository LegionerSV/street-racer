import argparse
import hashlib
import json
from itertools import combinations
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter


REQUIRED_ROLES = ('silhouette', 'glass', 'headlights', 'taillights', 'wing')
RENDER_SUFFIXES = {'beauty': '', 'mask': '-mask', 'parts': '-parts'}
HIGH_CHANNEL = [255 if v > 170 else 0 for v in range(256)]
LOW_CHANNEL = [255 if v < 70 else 0 for v in range(256)]
PART_CHANNELS = {
    'glass': (HIGH_CHANNEL, LOW_CHANNEL, HIGH_CHANNEL),
    'headlights': (HIGH_CHANNEL, HIGH_CHANNEL, LOW_CHANNEL),
    'taillights': (HIGH_CHANNEL, LOW_CHANNEL, LOW_CHANNEL),
    'wing': (LOW_CHANNEL, HIGH_CHANNEL, HIGH_CHANNEL),
}


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def verify_render(directory, version, camera_file, cameras):
    manifest_path = directory / f'{version}-render-info.json'
    render = json.loads(manifest_path.read_text(encoding='utf-8-sig'))
    if render['inputs_stable'] is not True or render['camera_sha256'] != sha256(camera_file):
        raise ValueError('Камеры Godot изменились либо не совпадает SHA-256')
    models = render['models']
    if sorted(Path(path).name for path in models) != sorted({camera['file'] for camera in cameras.values()}):
        raise ValueError('В отчёте Godot отсутствуют ожидаемые GLB или указаны другие')
    for path, digest in models.items():
        file = Path(path)
        if not file.is_absolute() or sha256(file) != digest:
            raise ValueError(f'Не совпадает SHA-256 GLB: {file.name}')
    expected = {(photo, render_pass) for photo in cameras for render_pass in RENDER_SUFFIXES}
    frames = render['frames']
    if len(frames) != len(expected) or {(frame['photo'], frame['pass']) for frame in frames} != expected:
        raise ValueError('Неполный набор кадров Godot или повторяющийся кадр')
    for frame in frames:
        photo = frame['photo']
        path = directory / f"{photo}-{version}{RENDER_SUFFIXES[frame['pass']]}.png"
        if [frame['width'], frame['height']] != cameras[photo]['frame'] or sha256(path) != frame['sha256']:
            raise ValueError(f'Не совпадает размер или SHA-256 кадра Godot: {path.name}')
    return {'sha256': sha256(manifest_path), 'engine': render['engine']['string'], 'models': models}


def reference_mask(size, spec):
    mask = Image.new('L', size)
    draw = ImageDraw.Draw(mask)
    for polygon in spec['polygons']:
        draw.polygon([tuple(point) for point in polygon], fill=255)
    for polygon in spec.get('holes', []):
        draw.polygon([tuple(point) for point in polygon], fill=0)
    return mask


def load_binary_mask(path, size):
    with Image.open(path) as image:
        if image.size != size:
            raise ValueError(f'Размеры маски и фото различаются: {path.name}')
        return image.convert('L').point([0] * 128 + [255] * 128)


def predicted_mask(frame, role):
    red, green, blue = (channel.point(table) for channel, table in zip(frame.split(), PART_CHANNELS[role]))
    return ImageChops.darker(ImageChops.darker(red, green), blue)


def compare(truth, prediction):
    union = ImageChops.lighter(truth, prediction).histogram()[255]
    if union == 0:
        return None
    common = ImageChops.darker(truth, prediction).histogram()[255]
    return 100 * common / union


def save_overlay(photo, truth, prediction, destination):
    overlay = Image.blend(photo, Image.new('RGB', photo.size, '#101721'), .3)
    for mask, color in [(truth, '#63ffbf'), (prediction, '#ff8e68')]:
        border = ImageChops.subtract(
            mask.filter(ImageFilter.MaxFilter(3)),
            mask.filter(ImageFilter.MinFilter(3)),
        )
        overlay.paste(color, (0, 0), border)
    overlay.save(destination)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--directory', type=Path, required=True)
    parser.add_argument('--version', required=True)
    parser.add_argument('--threshold', type=float, default=90)
    parser.add_argument('--silhouette-threshold', type=float)
    parser.add_argument('--headlight-threshold', type=float)
    parser.add_argument('--require-complete', action='store_true')
    parser.add_argument('--verify-render', action='store_true')
    args = parser.parse_args()
    silhouette_threshold = args.threshold if args.silhouette_threshold is None else args.silhouette_threshold
    headlight_threshold = args.threshold if args.headlight_threshold is None else args.headlight_threshold
    thresholds = {'silhouette': silhouette_threshold, 'headlights': headlight_threshold}
    directory = args.directory.resolve()
    annotations = json.loads((directory / 'parts.json').read_text(encoding='utf-8-sig'))
    camera_file = directory / 'reference-cameras.json'
    if args.require_complete or args.verify_render:
        cameras = json.loads(camera_file.read_text(encoding='utf-8-sig'))
        if not cameras or cameras.keys() != annotations.keys():
            parser.error('Для полной проверки требуется разметка каждого кадра из reference-cameras.json')
    if args.verify_render:
        try:
            render_manifest = verify_render(directory, args.version, camera_file, cameras)
        except (OSError, KeyError, ValueError) as error:
            parser.error(str(error))
    results = {}
    inputs = {}
    conflicts = []
    passed = True
    for photo, parts in annotations.items():
        results[photo] = {}
        image = Image.open(directory / f'{photo}-ref.png').convert('RGB')
        frame = Image.open(directory / f'{photo}-{args.version}-parts.png').convert('RGB')
        inputs[photo] = {
            'photo_sha256': sha256(directory / f'{photo}-ref.png'),
            'render_sha256': sha256(directory / f'{photo}-{args.version}-parts.png'),
        }
        if frame.size != image.size:
            raise ValueError(f'Размеры кадра и фото различаются: {photo}')
        roles = dict.fromkeys((*parts, *REQUIRED_ROLES)) if args.require_complete else parts
        exclusive_masks = {}
        for role in roles:
            spec = parts.get(role, {'status': 'untraced'})
            status = spec['status']
            if role != 'silhouette' and status == 'excluded' and isinstance(spec.get('reason'), str) and spec['reason'].strip():
                results[photo][role] = {
                    'status': 'excluded', 'reason': spec['reason'],
                    'similarity': None, 'error': None,
                }
                continue
            if role != 'silhouette' and status == 'hidden':
                results[photo][role] = {'status': 'hidden', 'similarity': None, 'error': None}
                continue
            mask_file = spec.get('mask_file') if role == 'silhouette' else None
            measured_status = ('traced',) if role == 'silhouette' else ('traced', 'partial')
            if status not in measured_status or not (spec.get('polygons') or mask_file):
                results[photo][role] = {'status': 'unmeasured', 'similarity': None, 'error': None}
                passed = False
                continue
            if mask_file:
                if Path(mask_file).name != mask_file:
                    raise ValueError('mask_file должен быть именем файла в каталоге проверки')
                truth = load_binary_mask(directory / mask_file, image.size)
                inputs[photo]['silhouette_truth_sha256'] = sha256(directory / mask_file)
            else:
                truth = reference_mask(image.size, spec)
            if role == 'silhouette':
                rendered_mask = directory / f'{photo}-{args.version}-mask.png'
                prediction = load_binary_mask(rendered_mask, image.size)
                inputs[photo]['silhouette_render_sha256'] = sha256(rendered_mask)
            else:
                prediction = predicted_mask(frame, role)
            similarity = compare(truth, prediction)
            threshold = thresholds.get(role, args.threshold)
            accepted = similarity is not None and similarity >= threshold
            passed = passed and accepted
            pixels = truth.histogram()[255]
            results[photo][role] = {
                'status': 'pass' if accepted else 'fail',
                'threshold': threshold,
                'similarity': round(similarity, 3) if similarity is not None else None,
                'error': round(100 - similarity, 3) if similarity is not None else None,
                'reference_pixels': pixels,
                'model_pixels': prediction.histogram()[255],
            }
            save_overlay(image, truth, prediction, directory / f'{photo}-{role}-overlay.png')
            truth.save(directory / f'{photo}-{role}-truth.png')
            if args.require_complete and role in REQUIRED_ROLES and role != 'silhouette':
                exclusive_masks[role] = (truth, (100 - threshold) * pixels)
        for (first, (a, allowance_a)), (second, (b, allowance_b)) in combinations(exclusive_masks.items(), 2):
            overlap = ImageChops.darker(a, b).histogram()[255]
            if overlap * 100 > allowance_a + allowance_b:
                conflicts.append({'photo': photo, 'roles': [first, second], 'overlap_pixels': overlap,
                                  'allowed_missing_pixels': (allowance_a + allowance_b) / 100})
                passed = False
    report = {'passed': passed, 'threshold': args.threshold, 'require_complete': args.require_complete,
              'silhouette_threshold': silhouette_threshold,
              'headlight_threshold': headlight_threshold, 'photos': results,
              'inputs': inputs,
              'annotations_sha256': sha256(directory / 'parts.json')}
    if camera_file.exists():
        report['cameras_sha256'] = sha256(camera_file)
    if args.verify_render:
        report['render_manifest'] = render_manifest
    if args.require_complete:
        report['reference_conflicts'] = conflicts
    output = directory / f'{args.version}-parts-metrics.json'
    output.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps(report, ensure_ascii=True))
    return 0 if passed else 1


if __name__ == '__main__':
    raise SystemExit(main())

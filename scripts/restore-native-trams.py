import argparse
from base64 import b64decode, b64encode
import json
from pathlib import Path
from shutil import copyfileobj
import subprocess
from zipfile import ZipFile

parser = argparse.ArgumentParser(description="Вернуть линии трамвая из предыдущего кэша того же снимка OSM.")
parser.add_argument("current", type=Path, help="Действующий кэш с остальными данными карты")
parser.add_argument("earlier", type=Path, help="Предыдущий кэш с линиями tram")
parser.add_argument("output", type=Path, help="Путь к новому файлу карты")
args = parser.parse_args()
current, earlier, output = args.current.resolve(), args.earlier.resolve(), args.output.resolve()
if output in (current, earlier) or output.exists():
    parser.error("Укажите свободный путь к новому кэшу.")
suffix = '.tile.json.br'
node_program = """
const zlib = require('node:zlib');
const readline = require('node:readline');
const decode = raw => JSON.parse(zlib.brotliDecompressSync(Buffer.from(raw, 'base64')));
readline.createInterface({input: process.stdin}).on('line', line => {
    const [old, base] = JSON.parse(line);
    const original = decode(old);
    const trams = original.elements.filter(e => e.type === 'way' && e.tags?.railway === 'tram');
    if (!trams.length) {console.log('null'); return;}
    const current = decode(base);
    const existing = new Set(current.elements.map(e => e.type + '/' + e.id));
    const nodes = new Set(trams.flatMap(e => e.nodes ?? []));
    const additions = original.elements.filter(e =>
      !existing.has(e.type + '/' + e.id) &&
      (e.type === 'way' && e.tags?.railway === 'tram' || e.type === 'node' && nodes.has(e.id)));
    if (!additions.length) {console.log('null'); return;}
    const ids = additions.filter(e => e.type === 'way').map(e => e.id);
    current.elements.push(...additions);
    const contents = zlib.brotliCompressSync(Buffer.from(JSON.stringify(current)), {
      params: {[zlib.constants.BROTLI_PARAM_QUALITY]: 4}
    });
    console.log(JSON.stringify([contents.toString('base64'), ids]));
});
"""
staging = output.with_suffix(output.suffix + '.tmp')
output.parent.mkdir(parents=True, exist_ok=True)
ids = set()
tiles = 0
try:
    staging.touch(exist_ok=False)
except FileExistsError:
    parser.error("Временный файл уже существует. Выберите другой путь к новому кэшу.")
try:
    if output.exists():
        parser.error("Укажите свободный путь к новому кэшу.")
    with ZipFile(current) as base, ZipFile(earlier) as old, ZipFile(staging, 'w') as destination, \
            subprocess.Popen(['node', '-e', node_program], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                             text=True, encoding='ascii', bufsize=1) as node:
        for archive in (base, old):
            if archive.read("version") != b"street-racer-source-1":
                raise ValueError(f"Неподдерживаемый кэш: {archive.filename}")
        earlier_tiles = {entry.filename: entry.CRC for entry in old.infolist() if entry.filename.endswith(suffix)}
        for entry in base.infolist():
            name = entry.filename
            if name in earlier_tiles and earlier_tiles[name] != entry.CRC:
                data = [b64encode(archive.read(name)).decode('ascii') for archive in (old, base)]
                node.stdin.write(json.dumps(data) + '\n')
                node.stdin.flush()
                result = json.loads(node.stdout.readline())
                if result:
                    destination.writestr(name, b64decode(result[0]))
                    ids.update(result[1])
                    tiles += 1
                    continue
            with base.open(entry) as before, destination.open(entry, 'w') as after:
                copyfileobj(before, after)
        node.stdin.close()
        if node.wait() or not tiles:
            raise RuntimeError("В старом кэше нет подходящих линий для восстановления")
    if output.exists():
        raise FileExistsError(output)
    staging.rename(output)
finally:
    staging.unlink(missing_ok=True)
print(f"Восстановлено линий трамвая: {len(ids)}. Обновлено тайлов: {tiles}.")

"""Package and verify the Windows x64 Godot export."""
import argparse
import json
from pathlib import Path
from shutil import copyfile
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("export", type=Path)
    parser.add_argument("archive", type=Path)
    parser.add_argument("unpack", type=Path)
    parser.add_argument("nuget_packages", type=Path)
    parser.add_argument("--map-cache", type=Path)
    args = parser.parse_args()
    source = args.export.resolve(strict=True)
    archive = args.archive.resolve()
    unpack = args.unpack.resolve()
    if source in archive.parents or source in unpack.parents:
        raise ValueError("ZIP and verification directory must be outside the export")
    if unpack.exists():
        raise FileExistsError(unpack)

    runtime = source / "data_Nevsky_windows_x86_64"
    config = json.loads((runtime / "Nevsky.runtimeconfig.json").read_text(encoding="utf-8"))
    included = config["runtimeOptions"]["includedFrameworks"]
    net = next(f for f in included if f["name"] == "Microsoft.NETCore.App")
    package = args.nuget_packages / "microsoft.netcore.app.runtime.win-x64" / net["version"]
    licenses = source / "licenses"
    licenses.mkdir(exist_ok=True)
    for name in ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"):
        copyfile(package / name, licenses / ("dotnet-" + name))
    instructions = (
        "Street Racer · Windows x64\n\n"
        "Распакуйте ZIP целиком в одну папку и откройте StreetRacer.exe.\n"
        "Выберите район и нажмите «Выехать на улицы». Карта Петербурга доступна без сети.\n\n"
        "WASD / стрелки — управление, Пробел — ручник, газ + Shift — нитро, R — на дорогу.\n"
        "E — начать заезд у зелёного маркера или закрыть результат, Esc — пауза.\n\n"
        "Дороги и здания © OpenStreetMap contributors, ODbL 1.0\n"
        "https://www.openstreetmap.org/copyright\n"
        "Высоты Mapzen Terrain Tiles\n"
        "https://github.com/tilezen/joerd/blob/master/docs/attribution.md\n"
        "Движок Godot Engine · https://godotengine.org/license/\n"
    )
    if args.map_cache is not None:
        cache = source / "SaintPetersburg.srtmap"
        if args.map_cache.resolve(strict=True) != cache:
            copyfile(args.map_cache, cache)
        instructions += (
            "\nЗа пределами подробной карты центра кварталы строятся из SaintPetersburg.srtmap по ходу поездки.\n"
            "Приближайте улицы колесом и перемещайте карту правой кнопкой мыши.\n"
            "Выберите улицу левой кнопкой мыши и нажмите «Выехать на улицы».\n"
            "Замеры записываются в %APPDATA%\\Godot\\app_userdata\\Street Racer\\streaming-last.jsonl.\n"
            "Параметр -- --baked-map запускает прежнюю карту центра для сравнения.\n"
        )
    (source / "Прочти меня.txt").write_text(instructions, encoding="utf-8")
    required = {"StreetRacer.exe", "StreetRacer.pck", "Прочти меня.txt"}
    required.update(f"{runtime.name}/{name}" for name in ("coreclr.dll", "hostfxr.dll", "Nevsky.dll"))
    if not all((source / name).is_file() for name in required):
        raise FileNotFoundError("Incomplete Windows export")
    with ZipFile(archive, "w", compression=ZIP_DEFLATED, compresslevel=3) as output:
        files = [source / name for name in required if "/" not in name]
        for folder in (runtime, licenses):
            files.extend(file for file in folder.rglob("*") if file.is_file())
        for file in sorted(files):
            output.write(file, file.relative_to(source))
        if args.map_cache is not None:
            output.write(cache, cache.name, compress_type=ZIP_STORED)
            required.add(cache.name)
    with ZipFile(archive) as zipped:
        if zipped.testzip() is not None or not required <= set(zipped.namelist()):
            raise ValueError("Incomplete or damaged ZIP")
        zipped.extractall(unpack)
        print(f"{len(zipped.infolist())} files, .NET {net['version']}, {archive.stat().st_size:,} bytes")
        print(f"Verified extraction: {unpack}")


if __name__ == "__main__":
    main()

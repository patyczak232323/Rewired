"""Builds the example projects into Assets/Resources/BundledProjects.

    python3 Tools/ExampleBuilder/build.py            build all
    python3 Tools/ExampleBuilder/build.py Basics     build one
    python3 Tools/ExampleBuilder/build.py --preview DIR   also draw each chip into DIR (needs Pillow)
"""

import hashlib
import os
import shutil
import sys

import projects
import rw

ROOT = os.path.abspath(os.path.join(projects.HERE, "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Resources", "BundledProjects")

FOLDER_META = """fileFormatVersion: 2
guid: {guid}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""
TEXT_META = """fileFormatVersion: 2
guid: {guid}
TextScriptImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def guid(path):
    # the same file always gets the same id, so building again changes nothing
    rel = os.path.relpath(path, ROOT).replace(os.sep, "/")
    return hashlib.md5(("rewired-example:" + rel).encode()).hexdigest()


def write_metas(folder):
    for dirpath, dirnames, filenames in os.walk(folder):
        for d in dirnames:
            p = os.path.join(dirpath, d)
            with open(p + ".meta", "w") as f:
                f.write(FOLDER_META.format(guid=guid(p)))
        for n in filenames:
            if n.endswith(".meta"):
                continue
            p = os.path.join(dirpath, n)
            with open(p + ".meta", "w") as f:
                f.write(TEXT_META.format(guid=guid(p)))
    with open(folder + ".meta", "w") as f:
        f.write(FOLDER_META.format(guid=guid(folder)))


def main(args):
    preview_dir = None
    if "--preview" in args:
        i = args.index("--preview")
        preview_dir = args[i + 1]
        del args[i:i + 2]
    rw.STRICT = True
    for make in projects.ALL:
        p = make()
        if args and p.name not in args:
            continue
        folder = os.path.join(OUT, p.name)
        if os.path.isdir(folder):
            shutil.rmtree(folder)
        print(p.name)
        built = p.write(folder)
        write_metas(folder)
        if preview_dir:
            import preview
            os.makedirs(os.path.join(preview_dir, p.name), exist_ok=True)
            for name, j in built.items():
                preview.render(j, p.descs, os.path.join(preview_dir, p.name, name.replace(" ", "_") + ".png"), scale=50)


if __name__ == "__main__":
    main(sys.argv[1:])

"""Write Finder's view on the mounted HFS+ volume and check it after compression."""
import os
import sys
from pathlib import Path

from ds_store import DSStore
from mac_alias import Alias


BOUNDS = "{{150, 140}, {640, 396}}"
POSITIONS = {"NightPrint.app": (129, 246), "Applications": (511, 246)}
BACKGROUND = ".background/Install.tiff"
WINDOW = {
    "WindowBounds": BOUNDS,
    "ShowToolbar": False,
    "ShowStatusBar": False,
    "ShowPathbar": False,
    "ShowTabView": False,
    "ContainerShowSidebar": False,
    "ShowSidebar": False,
    "SidebarWidth": 0,
    "PreviewPaneVisibility": False,
}
VIEW = {
    "viewOptionsVersion": 1,
    "backgroundType": 2,
    "arrangeBy": "none",
    "gridOffsetX": 0.0,
    "gridOffsetY": 0.0,
    "gridSpacing": 100.0,
    "scrollPositionX": 0.0,
    "scrollPositionY": 0.0,
    "iconSize": 108.0,
    "textSize": 13.0,
    "labelOnBottom": True,
    "showIconPreview": True,
    "showItemInfo": False,
}


def configure(root):
    # A normal path in the temporary build directory will not resolve on another Mac.
    # Reference the background by its catalog ID on the final filesystem instead.
    alias = Alias.for_file(str(root / BACKGROUND))
    alias.volume.posix_path = b"/Volumes/NightPrint"
    with DSStore.open(str(root / ".DS_Store"), "w+") as store:
        store["."]["vSrn"] = (b"long", 1)
        store["."]["icvl"] = (b"type", b"icnv")
        store["."]["bwsp"] = WINDOW
        store["."]["icvp"] = dict(VIEW, backgroundImageAlias=alias.to_bytes())
        for name, point in POSITIONS.items():
            store[name]["Iloc"] = point


def verify(root):
    assert {p.name for p in root.iterdir() if not p.name.startswith(".")} == set(POSITIONS)
    assert os.readlink(root / "Applications") == "/Applications"
    assert (root / "NightPrint.app/Contents/MacOS/NightPrint").is_file()
    with DSStore.open(str(root / ".DS_Store"), "r") as store:
        assert store["."]["icvl"] == (b"type", b"icnv")
        assert store["."]["bwsp"] == WINDOW
        view = store["."]["icvp"]
        assert all(view[key] == value for key, value in VIEW.items())
        target = Alias.from_bytes(view["backgroundImageAlias"]).target
        assert target.cnid == (root / BACKGROUND).stat().st_ino
        for name, point in POSITIONS.items():
            assert store[name]["Iloc"] == point
    print("PASS Finder 640x396, drag NightPrint.app (129,246) to /Applications (511,246), background alias verified")


if __name__ == "__main__":
    action, path = sys.argv[1:]
    {"configure": configure, "verify": verify}[action](Path(path).resolve())

import json
import tempfile
import unittest
from pathlib import Path

from PIL import Image

from hybrid import build
from dos.woodcuts import aligned


class HybridTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.base = Path(temp.name)
        self.output = self.base / "result"
        self.image = Image.new("RGBA", (8, 8), "red")
        self.image.save(self.base / "art.png")
        (self.base / "art.svg").write_text("<svg/>")
        self.entries = {
            "selected": {"file": "art.png", "svg": "art.svg", "inputHash": "old"},
            "fallback": {"file": "art.png", "remap": "art.png"},
        }
        (self.base / "manifest.json").write_text(json.dumps({"format": 1, "entries": self.entries}))

    def test_override_invalidates_vector_and_keeps_original(self):
        build(self.base, self.output, [("win-map", [("selected", self.image)])])
        result = json.loads((self.output / "manifest.json").read_text())["entries"]
        self.assertNotIn("svg", result["selected"])
        self.assertNotEqual("old", result["selected"]["inputHash"])
        self.assertEqual(self.entries["fallback"], result["fallback"])
        self.assertEqual((self.base / "art.png").read_bytes(), (self.output / "art.png").read_bytes())
        self.assertEqual(self.entries, json.loads((self.base / "manifest.json").read_text())["entries"])

    def test_invalid_override_never_publishes(self):
        for key, image in [("fallback", self.image), ("selected", self.image.resize((7, 8))),
                           ("selected", Image.new("RGBA", (8, 8)))]:
            with self.assertRaises(ValueError):
                build(self.base, self.output, [("win-map", [(key, image)])])
            self.assertFalse(self.output.exists())

    def test_woodcut_offset_and_unrelated_image(self):
        art = Image.new("RGBA", (192, 113), "black")
        art.paste("white", (18, 40, 92, 70))
        source = Image.new("RGBA", (192, 115))
        source.paste(art, (0, 2))
        self.assertEqual(art.tobytes(), aligned(source, art).tobytes())
        self.assertIsNone(aligned(source, art.transpose(Image.Transpose.FLIP_LEFT_RIGHT)))

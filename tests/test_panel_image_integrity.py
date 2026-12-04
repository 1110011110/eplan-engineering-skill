"""Exercise panel macro selection with real and damaged linked images, without EPLAN."""

import base64
import struct
import unittest
import zlib

if __package__:
    from . import test_panel_autofallback as panel
else:
    import test_panel_autofallback as panel


ADAM7_PASSES = [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4),
                (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)]


def png_fixture(width, height, compressed, interlace=0, bit_depth=8, color_type=0):
    def chunk(kind, body):
        return (struct.pack(">I", len(body)) + kind + body +
                struct.pack(">I", zlib.crc32(kind + body)))

    header = struct.pack(">IIBBBBB", width, height, bit_depth, color_type, 0, 0, interlace)
    middle = len(compressed) // 2
    image = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) +
             chunk(b"IDAT", compressed[:middle]) + chunk(b"IDAT", compressed[middle:]) + chunk(b"IEND", b""))
    return 'Convert.FromBase64String("' + base64.b64encode(image).decode("ascii") + '")'


@unittest.skipUnless(panel.CSC.is_file(), "Windows .NET Framework C# compiler is required")
class PanelImageIntegrityTests(unittest.TestCase):
    def run_image_cases(self, cases):
        methods = panel.members(
            panel.ARTICLES, "HealthyPanelMacro", "PanelArcPoints", "PanelImageExists",
            "ResolvePanelImage", "ValidPanelImage", "ValidPanelSvg", "ValidPanelPng", "SelectPanelMacro",
        )
        fixtures = """
            static string Macro(string image) {
                string elements = "<O89 A1651='0/0' A1652='20/40'/>" +
                    (image == null ? "<O31 A531='3/9' A532='16/9'/>" :
                    "<O91 A1651='0/0' A1652='20/40' A1671='" + image + "'/>");
                string path = Path.GetFullPath((image ?? "vector") + ".ema");
                File.WriteAllText(path, "<EplanPxfRoot Type='WindowMacro'><MacroVariant MacroFuncType='6' " +
                    "VariantId='0'><O4>" + elements + "</O4></MacroVariant></EplanPxfRoot>");
                return path;
            }
            static bool Healthy(string path) { return HealthyPanelMacro(path, new[] {0}, s => s, null); }
            static void Reject(string name, byte[] data) {
                File.WriteAllBytes(name, data);
                string rejected = Macro(name), vector = Macro(null);
                Need(!Healthy(rejected), "accepted damaged " + name);
                Need(Healthy(vector), "vector fallback unavailable");
                int calls = 0;
                Need(SelectPanelMacro(new[] { rejected }, new string[0], false, Healthy,
                    () => { calls++; return vector; }) == vector && calls == 1, "fallback for " + name);
            }
        """
        panel.PanelAutoFallbackTests().exercise(methods + fixtures, cases, panel.panel_geometry_rules())

    def test_damaged_image_cannot_rescue_a_hollow_rt6_frame(self):
        self.run_image_cases("""
            Reject("one-byte.png", new byte[] {137});
            Reject("garbage.jpg", Enumerable.Repeat((byte)255, 150).ToArray());
            Reject("wrong-format.gif", WhitePixel);
            Reject("truncated.png", WhitePixel.Take(WhitePixel.Length - 2).ToArray());
            Reject("no-png-pixels.png", WhitePixel.Take(33).Concat(WhitePixel.Skip(WhitePixel.Length - 12)).ToArray());
            byte[] zero = (byte[])WhitePixel.Clone(); zero[19] = 0;
            Reject("zero-width.png", zero);
            byte[] badDeflate = (byte[])WhitePixel.Clone(); badDeflate[41] = badDeflate[42] = 0;
            Reject("undecodable.png", badDeflate);
            using (var bitmap = new System.Drawing.Bitmap(3, 2)) {
                foreach (var format in new[] {System.Drawing.Imaging.ImageFormat.Jpeg,
                        System.Drawing.Imaging.ImageFormat.Gif, System.Drawing.Imaging.ImageFormat.Bmp}) {
                    using (var stream = new MemoryStream()) {
                        bitmap.Save(stream, format);
                        byte[] data = stream.ToArray();
                        Reject("truncated." + (format.Equals(System.Drawing.Imaging.ImageFormat.Jpeg) ?
                            "jpg" : format.ToString().ToLowerInvariant()), data.Take(data.Length - 2).ToArray());
                    }
                }
            }
            Reject("incomplete.svg", Encoding.UTF8.GetBytes("<svg"));
            Reject("zero.svg", Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 10 10' width='0'/>"));
        """)

    def test_real_photos_and_scalable_panel_images_keep_the_original_macro(self):
        self.run_image_cases("""
            using (var bitmap = new System.Drawing.Bitmap(3, 2)) {
                bitmap.SetPixel(1, 1, System.Drawing.Color.DarkSlateBlue);
                foreach (var format in new[] {System.Drawing.Imaging.ImageFormat.Jpeg,
                        System.Drawing.Imaging.ImageFormat.Png, System.Drawing.Imaging.ImageFormat.Bmp,
                        System.Drawing.Imaging.ImageFormat.Gif, System.Drawing.Imaging.ImageFormat.Tiff}) {
                    string name = "panel." + format.ToString().ToLowerInvariant();
                    bitmap.Save(name, format);
                    Need(Healthy(Macro(name)), "real 3 x 2 " + name);
                }
            }
            File.WriteAllBytes("one-pixel.PNG", BluePixel);
            File.WriteAllText("panel.svg", "<svg xmlns='http://www.w3.org/2000/svg' width='2.5mm' height='6mm'>" +
                "<path d='M0 0L1 2'/></svg>");
            File.WriteAllText("viewbox.svg", "<svg xmlns='http://www.w3.org/2000/svg' viewBox='-1 2 20 40'>" +
                "<circle r='2'/></svg>");
            foreach (var file in new[] {"one-pixel.PNG", "panel.svg", "viewbox.svg"}) {
                string master = Macro(file);
                Need(SelectPanelMacro(new[] {master}, new string[0], false, Healthy,
                    () => { throw new Exception("unexpected fallback for " + file); }) == master, file);
            }
        """)

    def test_compressed_png_scanlines_must_match_the_header(self):
        # A grayscale Adam7 image with seven differently sized passes and two IDAT records.
        rows = b"".join(b"\0" + bytes(x + y for x in range(x0, 9, dx))
                        for x0, y0, dx, dy in ADAM7_PASSES for y in range(y0, 9, dy))
        good = png_fixture(9, 9, zlib.compress(rows), 1)
        short = png_fixture(9, 9, zlib.compress(rows[:-1]), 1)
        bad_checksum = bytearray(zlib.compress(rows))
        bad_checksum[-1] ^= 255
        bad = png_fixture(9, 9, bad_checksum, 1)
        self.run_image_cases(f"""
            File.WriteAllBytes("interlaced.png", {good});
            Need(Healthy(Macro("interlaced.png")), "multi-record Adam7 scanlines");
            Reject("missing-pixel.png", {short});
            Reject("invalid-zlib-checksum.png", {bad});
        """)

    def test_only_scanline_filter_bytes_are_restricted_across_inflate_buffers(self):
        # The second filter is one byte before, exactly at, or one byte past the 4096-byte read boundary.
        cases = [f'Reject("invalid-row-filter.png", {png_fixture(1, 1, zlib.compress(bytes([5, 124])))});']
        for width in (4094, 4095, 4096):
            rows = bytearray().join(bytes([f]) + b"\x05" * width for f in range(5))
            name = f"five-filters-{width}.png"
            cases.append(f'File.WriteAllBytes("{name}", {png_fixture(width, 5, zlib.compress(rows))});')
            cases.append(f'Need(Healthy(Macro("{name}")), "legal filters and pixel byte five at width {width}");')
            rows[width + 1] = 5
            cases.append(f'Reject("bad-{name}", {png_fixture(width, 5, zlib.compress(rows))});')
        self.run_image_cases("\n".join(cases))

    def test_adam7_filter_offsets_follow_each_packed_pass(self):
        cases = []
        for width, height in ((17, 9), (1, 5)):
            rows = bytearray()
            starts = []
            for x, y, dx, dy in ADAM7_PASSES:
                columns = len(range(x, width, dx))
                if not columns or y >= height:
                    continue
                starts.append(len(rows))
                for row in range(y, height, dy):
                    rows.append(row % 5)
                    rows.extend(b"\x05" * ((columns + 7) // 8))
            name = f"packed-adam7-{width}.png"
            valid = png_fixture(width, height, zlib.compress(rows), interlace=1, bit_depth=1)
            cases.append(f'File.WriteAllBytes("{name}", {valid});')
            cases.append(f'Need(Healthy(Macro("{name}")), "valid packed pixels and empty passes");')
            for offset in starts:
                invalid = rows.copy()
                invalid[offset] = 5
                bad = png_fixture(width, height, zlib.compress(invalid), interlace=1, bit_depth=1)
                cases.append(f'Reject("bad-{offset}-{name}", {bad});')
        self.run_image_cases("\n".join(cases))

    def test_color_scanline_filter_offsets_include_all_channels_and_sample_bytes(self):
        cases = []
        for mode, color_type, channels, bit_depth in (("rgba8", 6, 4, 8), ("rgb16", 2, 3, 16)):
            width, height = 7, 3
            payload = b"\x05" * (width * channels * (bit_depth // 8))
            rows = bytearray().join(bytes([f]) + payload for f in range(height))
            valid = png_fixture(width, height, zlib.compress(rows), bit_depth=bit_depth, color_type=color_type)
            cases.append(f'File.WriteAllBytes("{mode}.png", {valid});')
            cases.append(f'Need(Healthy(Macro("{mode}.png")), "valid {mode} pixel values");')
            rows[1 + len(payload)] = 5
            invalid = png_fixture(width, height, zlib.compress(rows), bit_depth=bit_depth, color_type=color_type)
            cases.append(f'Reject("bad-{mode}.png", {invalid});')
        self.run_image_cases("\n".join(cases))

    def test_icons_and_windows_metafiles_keep_the_original_macro(self):
        self.run_image_cases("""
            using (var stream = File.OpenWrite("panel.ico"))
                System.Drawing.SystemIcons.Application.Save(stream);
            // Single 16 x 16 PNG-encoded icon and a placeable WMF with a rectangle.
            File.WriteAllBytes("png-icon.ico", Convert.FromBase64String(
                "AAABAAEAEBAAAAAAIABSAAAAFgAAAIlQTkcNChoKAAAADUlIRFIAAAAQAAAAEAgCAAAAkJFoNgAAABlJREFUeNpjZGRiZiAFMDGQCEY1jGoYOhoARmIAJjkqytMAAAAASUVORK5CYII="));
            File.WriteAllBytes("panel.wmf", Convert.FromBase64String(
                "183GmgAAAAAAABQAKACgBQAAAACNUgEACQAAAx0AAAAAAAcAAAAAAAUAAAALAgAAAAAFAAAADAIoABQABwAAABsEIwASAAQAAgADAAAAAAA="));
            using (var bitmap = new System.Drawing.Bitmap(32,32))
            using (var screen = System.Drawing.Graphics.FromImage(bitmap)) {
                IntPtr hdc = screen.GetHdc();
                try {
                    using (var emf = new System.Drawing.Imaging.Metafile("panel.emf", hdc))
                    using (var canvas = System.Drawing.Graphics.FromImage(emf))
                        canvas.DrawRectangle(System.Drawing.Pens.Black, 0, 0, 16, 24);
                } finally { screen.ReleaseHdc(hdc); }
            }
            foreach (string name in new[] {"panel.ico", "png-icon.ico", "panel.wmf", "panel.emf"}) {
                Need(Healthy(Macro(name)), "genuine " + name);
                byte[] bytes = File.ReadAllBytes(name);
                Reject("damaged-" + name, bytes.Take(bytes.Length / 2).ToArray());
            }
        """)


if __name__ == "__main__":
    unittest.main()

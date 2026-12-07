"""Offline checks for seed creation, panel forms, and project-local part hydration."""

import hashlib
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
KIT = ROOT / "runtime" / "eplan-api-kit"
FORM = ROOT / "templates" / "forms" / "STANDARD_PANEL_4COL.f18"
FRAME = ROOT / "templates" / "frames" / "STANDARD_IEC_A4_LANDSCAPE.fn1"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"
sys.path.insert(0, str(ROOT))
from scripts import privacy_audit


def source(name):
    return (KIT / name).read_text(encoding="utf-8")


def member(name, identifier):
    code = source(name)
    match = re.search(r"^        (?:private|internal) static [^\n]+ " + identifier + r"\(", code, re.MULTILINE)
    if match is None:
        raise AssertionError(f"Missing runtime method {identifier}")
    end = code.index("\n        }", match.start())
    return code[match.start():end + len("\n        }")]


class ColdStartAssets(unittest.TestCase):
    def test_four_column_form(self):
        root = ElementTree.parse(FORM).getroot()
        name = FORM.stem
        self.assertEqual((root.tag, root.get("Type"), root.get("Name")), ("EplanPxfRoot", "Form", name))
        form = root.find("O51")
        self.assertEqual((form.get("A902"), form.get("A901")), (name, "29"))
        settings = form.find("P11")
        self.assertEqual((settings.get("P13007"), settings.get("P18061")), ("4", "4"))

        def x_position(node):
            return float(node.get("A501").split("/")[0])

        headers = sorted((node for node in form.findall("O30") if node.get("A501").endswith("/269.5")),
                         key=x_position)
        self.assertEqual([node.get("A511").split(";")[0] for node in headers],
                         ["zh_CN@项号", "zh_CN@设备标识符", "zh_CN@部件说明", "zh_CN@类型号"])
        for header in headers:
            self.assertIn("en_US@", header.get("A511"))
            self.assertIn("de_DE@", header.get("A511"))
            self.assertEqual(header.find("S54x505").get("A961"), "1.9")

        title = next(node for node in form.findall("O30") if node.get("A1") == "30/80700")
        self.assertEqual(title.get("A414"), "L")
        self.assertIn("de_DE@", title.get("A511"))
        title_style = title.find("S54x505")
        self.assertEqual((title_style.get("A961"), title_style.get("A966")), ("3.4", "7"))
        header_area = next(node for node in form.findall("O128") if node.get("A2096") == "0")
        self.assertEqual((header_area.get("A1651"), header_area.get("A1652")), ("12/267", "172/280"))

        fields = sorted(form.findall("O52"), key=x_position)
        self.assertEqual([(node.get("A941"), node.get("A943")) for node in fields],
                         [("20450", "20000"), ("20008", "20063"), ("20011", "20000"), ("22002", "117")])
        self.assertEqual([x_position(node) for node in fields], [19.5, 22.5, 46.5, 124.5])
        for text_field, expected_w, expected_h in zip(fields[1:], ("21.5", "75", "46.5"), ("1.7", "1.50", "1.55")):
            self.assertEqual(text_field.get("A404"), "33")
            style = text_field.find("S54x505")
            self.assertEqual((style.get("A961"), style.get("A965"), style.get("A967"), style.get("A968")),
                             (expected_h, "144", expected_w, "3.6"))

    def test_standard_frame_localization_and_structure_boxes(self):
        root = ElementTree.parse(FRAME).getroot()
        frame = root.find("O21")
        self.assertIsNotNone(frame)
        cjk = re.compile(r"[\u4e00-\u9fff]")
        for label in frame.findall("O30"):
            raw = label.get("A511") or ""
            entries = dict(part.split("@", 1) for part in raw.split(";") if "@" in part)
            self.assertIn("zh_CN", entries)
            self.assertIn("en_US", entries)
            self.assertIn("de_DE", entries)
            self.assertIsNone(cjk.search(entries["en_US"]),
                              f"Untranslated CJK in en_US@ on {label.get('A1')}: {entries['en_US']}")

        # Structure fields = / + / & and page title (11011) must use alignment-box auto-fit inside cell borders.
        structure_limits = {
            "53/76631": 305.0,  # page title (11011) inside x=201..305 before '=' divider
            "53/76632": 325.0,  # '=' field inside x=305..325
            "53/76633": 339.0,  # '+' field before '/' at x=339
            "53/76634": 384.0,  # '&' field before '/' at x=384
        }
        by_id = {node.get("A1"): node for node in frame.findall("O53")}
        for obj_id, max_x in structure_limits.items():
            node = by_id[obj_id]
            self.assertEqual(node.get("A404"), "33")
            style = node.find("S54x505")
            self.assertEqual(style.get("A965"), "144")
            x_start = float(node.get("A501").split("/")[0])
            box_w = float(style.get("A967"))
            box_h = float(style.get("A968"))
            self.assertGreater(box_w, 0.0)
            self.assertGreater(box_h, 0.0)
            self.assertLess(x_start + box_w, max_x)

    def test_form_payload_is_private_data_free(self):
        text = privacy_audit.scan_text(FORM)
        self.assertIsNotNone(text)
        self.assertNotRegex(text, r"(?i)<!DOCTYPE|<!ENTITY")
        root = ElementTree.fromstring(text)
        self.assertFalse(root.get("Source"))
        self.assertFalse(root.get("SourceProject"))
        for kind, pattern in {**privacy_audit.SENSITIVE, "internal-job-path": privacy_audit.JOB_PATHS}.items():
            with self.subTest(kind=kind):
                self.assertIsNone(pattern.search(text))
        # Pin the reviewed public asset without distributing private example identifiers.
        self.assertEqual(hashlib.sha256(FORM.read_bytes()).hexdigest(),
                         "bca3bbdf36042128c2529bdf6e9eb1c2ca41697a994d6ef13cd70deac3efc588")
        for value in ("公司", "F18_005_CN4"):
            self.assertNotIn(value, text)

    def test_seed_and_article_cli_wiring(self):
        cli = source("EplanProjectCli.cs")
        launcher = source("EplanApiLauncher.cs")
        seed = source("EplanProjectCli.Commands.cs")
        articles = source("EplanProjectCli.ProjectArticles.cs")
        release = source("EplanProjectCli.Release.cs")
        for flag in ("--from-eplan-base", "--forms", "--author", "--editor", "--company", "--project-description",
                     "--spec", "--catalog", "--macro-dir"):
            with self.subTest(flag=flag):
                self.assertIn(flag, cli)
                self.assertIn(flag, launcher)
        self.assertRegex(cli, r'case "create-2d-macro":.*"--representation"')
        self.assertIn('return SyncArticles(manager, input, output, options, version);', cli)
        self.assertRegex(cli, r'if \(command == "generate-pages".*\|\| command == "sync-articles"\)\s+AuthorizeWorkingCopy')
        self.assertIn('manager.CreateProject(projectPath, input)', seed)
        self.assertIn('PathMap.SubstitutePath("$(MD_TEMPLATES)")', seed)
        self.assertIn('new[] { ".zw1", ".zw9" }.Contains(extension', cli)
        self.assertIn('new[] { ".elk", ".zw1", ".zw9" }.Contains(sourceExtension', seed)
        self.assertLess(seed.index('var check = manager.OpenProject(projectPath, ProjectManager.OpenMode.ReadOnly'),
                        seed.index('WriteJson(Path.Combine(outputDirectory, "eplan-working-copy.json")'))
        self.assertIn('approvedWorkingCopy = true', seed)
        self.assertIn('ImportLocalProjectMasterData(project, inputs[index], names[index], "Forms")', release)
        self.assertIn('settings.SetStringSetting(key, original, 0);', release)
        self.assertIn("SetTitleFields(project, titleChanges);", seed)
        self.assertIn("VerifyTitleFields(check, titleChanges);", seed)
        self.assertLess(seed.index("articleSync = EnsureProjectArticles"), seed.index("EplanStandardGenerators.Generate"))
        self.assertIn("public static void HydrateProjectArticles(Project project", articles)
        sync = articles[articles.index("private static ProjectArticleSync EnsureProjectArticles"):]
        creation = sync.index("article.Create(project, item.number, item.variant)")
        import_master = sync.index(".LoadFromMasterdata()", creation)
        write = sync.index("WriteArticleMetadata(article, delta)", import_master)
        self.assertLess(creation, import_master)
        self.assertNotIn("ProjectArticleIndex(project)", sync[creation:write])
        self.assertIn("GetArticleReferences(null)", articles)
        self.assertIn("ProjectManager.OpenMode.ReadOnly", articles)
        self.assertIn('inCabinet["mountingFace"] = "柜内"', source("EplanProjectCli.Deliverables.cs"))


@unittest.skipUnless(CSC.is_file(), "Requires the Windows .NET Framework C# compiler, without EPLAN")
class ColdStartLogic(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.temp.cleanup)
        cls.directory = Path(cls.temp.name)
        cls.exe = cls.directory / "cold-start-offline.exe"
        harness = cls.directory / "ColdStartOffline.cs"
        methods = {
            "EplanProjectCli.Commands.cs": ("ParseOptions", "Option", "ListOption", "AutoSeedSource", "FindStandardBase"),
            "EplanProjectCli.Release.cs": ("ValidateReportFormNames", "SeedFormNames"),
            "EplanProjectCli.ProjectArticles.cs": ("ArticleRows", "ArticleText", "ArticlePartNumber",
                                                  "ArticleVariantNumber", "ArticleIdentity", "MatchCatalogArticle",
                                                  "PlanArticleMetadata", "ArticleDimension", "IsRt6ArticleMacro",
                                                  "IsRt1ArticleMacro", "HasSchematicVariantContent", "HasMacroVariant",
                                                  "AddArticleDimensions", "MissingArticleMetadata", "ArticleMetadataMatches"),
            "EplanProjectCli.Deliverables.cs": ("IsInCabinetFace",),
            "EplanSchematicDsl.cs": ("IsWideCjkChar", "EstimateTextWidthMm", "WrapTextToWidth",
                                     "FormatPageTitle", "FitTextToSingleLineWidth"),
        }
        article_source = source("EplanProjectCli.ProjectArticles.cs")
        metadata = article_source[article_source.index("        private sealed class ArticleMetadata"):
                                  article_source.index("        private sealed class ArticleChange")]
        harness.write_text(
            HARNESS_HEADER + metadata + "\n".join(member(filename, name) for filename, names in methods.items()
                                                   for name in names) + HARNESS_CASES, encoding="utf-8")
        result = subprocess.run(
            [str(CSC), "/nologo", "/langversion:5", "/codepage:65001", "/r:System.Web.Extensions.dll",
             f"/out:{cls.exe}", str(harness)], capture_output=True, text=True, errors="replace")
        if result.returncode:
            raise AssertionError(result.stdout + result.stderr)

    def run_case(self, case):
        result = subprocess.run([str(self.exe), case, str(self.directory), str(ROOT / "catalog" / "verified-parts.json")],
                                capture_output=True, text=True, errors="replace")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_seed_parameters_and_template_discovery(self):
        self.run_case("seed")

    def test_catalog_metadata_preservation_and_macro_validation(self):
        self.run_case("articles")

    def test_bilingual_cabinet_faces(self):
        self.run_case("faces")

    def test_page_title_wrapping_and_single_line_legend_fit(self):
        self.run_case("textfit")


HARNESS_HEADER = r"""
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Xml;

internal static class ColdStartOffline
{
    private static readonly StringComparer ArticleIdentityComparer = StringComparer.OrdinalIgnoreCase;

    private static object MarkerValue(IDictionary<string, object> row, string key)
    {
        object value;
        return row.TryGetValue(key, out value) ? value : null;
    }

    private static void Check(bool value, string description)
    {
        if (!value) throw new InvalidOperationException(description);
    }

    private static void Throws<T>(Action operation) where T : Exception
    {
        try { operation(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
"""


HARNESS_CASES = r"""
    private static void Main(string[] args)
    {
        switch (args[0])
        {
            case "seed": TestSeed(args[1]); break;
            case "articles": TestArticles(args[1], args[2]); break;
            case "faces": TestFaces(); break;
            case "textfit": TestTextFit(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    private static void TestSeed(string scratch)
    {
        var flags = new[] { "--from-eplan-base", "--forms", "--author", "--company", "--project-description" };
        var local = Path.Combine(scratch, "panel legend.f18");
        File.WriteAllText(local, "");
        var options = ParseOptions(new[] { "--from-eplan-base", "--forms", "F18_005.f18," + local,
            "--author", "Project Author", "--company", "Example Controls", "--project-description", "Panel One" }, 0, flags);
        Check(AutoSeedSource(null, options.ContainsKey("--from-eplan-base")) && AutoSeedSource("AUTO", true), "auto flag");
        Check(!AutoSeedSource("source.ZW9", false), "explicit base");
        Throws<ArgumentException>(() => AutoSeedSource("original.elk", true));
        Throws<ArgumentException>(() => AutoSeedSource(null, false));
        Throws<ArgumentException>(() => ParseOptions(new[] { "--company", "--from-eplan-base" }, 0, flags));
        Check(Option(options, "--author") == "Project Author" && Option(options, "--company") == "Example Controls" &&
            Option(options, "--project-description") == "Panel One", "title properties");
        Check(SeedFormNames(ListOption(options, "--forms")).SequenceEqual(new[] { "F18_005.f18", "panel legend.f18" }), "form paths");
        Throws<ArgumentException>(() => SeedFormNames(new[] { Path.GetFileName(local), local }));
        Throws<FileNotFoundException>(() => SeedFormNames(new[] { Path.Combine(scratch, "absent.f18") }));

        string root = Path.Combine(scratch, "Templates");
        string standard = Path.Combine(root, "CM");
        Directory.CreateDirectory(standard);
        Throws<FileNotFoundException>(() => FindStandardBase(new[] { root }));
        string gb = Path.Combine(standard, "GB_bas001.zw9");
        File.WriteAllText(gb, "");
        Check(FindStandardBase(new[] { root }) == gb, "GB fallback");
        string iec = Path.Combine(standard, "IEC_bas001.zw9");
        File.WriteAllText(iec, "");
        Check(FindStandardBase(new[] { root }) == iec, "prefer IEC over GB");
        string installed = Path.Combine(root, "EPLAN", "IEC_bas001.zw9");
        Directory.CreateDirectory(Path.GetDirectoryName(installed));
        File.WriteAllText(installed, "");
        Check(FindStandardBase(new[] { root }) == installed, "prefer current EPLAN folder over CM");
        string configured = Path.Combine(root, "IEC_bas001.zw9");
        File.WriteAllText(configured, "");
        Check(FindStandardBase(new[] { root }) == configured, "prefer the configured IEC template");
    }

    private static void TestArticles(string scratch, string catalogPath)
    {
        var catalog = (IDictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(catalogPath));
        var exact = ArticleRows(catalog, "parts").Where(row => Object.Equals(MarkerValue(row, "exact"), true)).ToArray();
        const string number = "SIE.6GK5008-0BA10-1AB2";
        const string order = "6GK5008-0BA10-1AB2";
        var part = MatchCatalogArticle(exact, number.ToLowerInvariant(), "1");
        Check(part != null && MatchCatalogArticle(exact, order, "1") == part, "exact prefixed and unique unprefixed identities");
        Check(MatchCatalogArticle(exact, "OTHER." + order, "1") == null, "different manufacturer");
        var variantRow = new Dictionary<string, object>(part) { { "variant", "2" } };
        Check(MatchCatalogArticle(new[] { part, variantRow }, number, "2") == variantRow, "exact variant precedence");
        Check(ArticleIdentity(number, "2") != ArticleIdentity(number, "1"), "keep variants separate");
        var unknown = PlanArticleMetadata("UNKNOWN.123", "1", new IDictionary<string, object>[0], null, null);
        Check(!unknown.HasValues, "unknown part stays unresolved");

        string schematic = Path.Combine(scratch, "schematic.ema");
        string invalid = Path.Combine(scratch, "invalid.ema");
        File.WriteAllText(schematic, "<EplanPxfRoot Type='WindowMacro'><MacroVariant MacroFuncType='1'/></EplanPxfRoot>");
        File.WriteAllText(invalid, "<!DOCTYPE EplanPxfRoot><EplanPxfRoot><MacroVariant MacroFuncType='6'/></EplanPxfRoot>");
        Check(!IsRt6ArticleMacro(schematic) && !IsRt6ArticleMacro(invalid), "reject schematic and unsafe macro");
        string macro = Path.Combine(scratch, number + ".ema");
        File.WriteAllText(macro, "<EplanPxfRoot Type='WindowMacro'><MacroVariant MacroFuncType='6'/></EplanPxfRoot>");
        var dimensions = new Dictionary<string, object> { { "width", 46 }, { "height", null }, { "depth", "Infinity" } };
        var device = new Dictionary<string, object> { { "partNr", number }, { "dimensionsMm", dimensions },
            { "typeNumber", "XB008" }, { "panelMacroPath", schematic } };
        Check(ArticlePartNumber(device) == number && ArticleVariantNumber(device) == "1", "device aliases");
        device["articleVariant"] = 2;
        Check(ArticleVariantNumber(device) == "2", "numeric device variant");
        var plan = PlanArticleMetadata(number, "1", new[] { device }, part, scratch);
        Check(plan.typeNumber == "XB008" && plan.orderNumber == order, "type and order metadata");
        Check(plan.width == 46 && plan.height == 100 && plan.depth == 87, "dimension precedence and fallback");
        Check(plan.groupSymbolMacro == macro, "only bind verified RT=6 macro");
        Check(PlanArticleMetadata(number, "2", new[] { device }, part, scratch).groupSymbolMacro == null, "macro variant isolation");
        AddArticleDimensions(device, plan);
        Check(ArticleDimension(dimensions, "width") == 46 && ArticleDimension(dimensions, "height") == 100 &&
            ArticleDimension(dimensions, "depth") == 87, "only fill missing or invalid dimensions");

        var current = new ArticleMetadata { typeNumber = "Approved type", width = 45, groupSymbolMacro = "approved.ema" };
        var delta = MissingArticleMetadata(current, plan);
        Check(delta.typeNumber == null && delta.width == 0 && delta.groupSymbolMacro == null, "preserve existing part");
        Check(delta.orderNumber == order && delta.height == 100 && delta.depth == 87, "fill missing fields");
        Check(!MissingArticleMetadata(plan, plan).HasValues && ArticleMetadataMatches(plan, plan), "idempotence and readback");
        Check(!ArticleMetadataMatches(current, plan), "detect dropped data on readback");
    }

    private static void TestFaces()
    {
        Check(new[] { "柜内", " In-Cabinet ", "INSIDE", " Panel", "cAbInEt " }.All(IsInCabinetFace), "cabinet aliases");
        Check(!new[] { null, "", "柜门", "设备现场", "outside", "cabinet-door" }.Any(IsInCabinetFace), "other mounting faces");
    }

    private static void TestTextFit()
    {
        // Short titles remain single-line untouched.
        Check(FormatPageTitle("+MCC1 控制柜安装板布局") == "+MCC1 控制柜安装板布局", "short title unchanged");
        Check(FormatPageTitle("手工换行\n长标题保留原样测试") == "手工换行\n长标题保留原样测试", "explicit newline preserved");

        // 21-char Chinese title wraps cleanly into 2 balanced lines <= 84 mm at 3.5 mm font.
        string wrappedTitle = FormatPageTitle("直流二十四伏高频稳压控制电源与双梳分配网络");
        string[] titleLines = wrappedTitle.Split('\n');
        Check(titleLines.Length == 2, "21-char title should wrap into 2 lines");
        Check(EstimateTextWidthMm(wrappedTitle, 3.5) <= 84.0 + 1e-6, "wrapped title must fit <= 84 mm");
        Check(Math.Abs(titleLines[0].Length - titleLines[1].Length) <= 3, "2-line title should be balanced");

        // 27-32 char Chinese descriptions stay verbatim untouched in 73 mm @ 1.50 mm font.
        string long27 = "主动力三相五线总进线隔离开关及短路保护断路器（十六安）";
        Check(FitTextToSingleLineWidth(long27, 73.0, 1.50) == long27, "27-char CJK fits verbatim");
        string wrappedSrc = "绿色齐平式常开瞬动启动\n复位操作按钮开关（二十二毫米）";
        Check(FitTextToSingleLineWidth(wrappedSrc, 73.0, 1.50) == "绿色齐平式常开瞬动启动复位操作按钮开关（二十二毫米）",
            "newline between CJK collapses cleanly without spurious spaces");

        // 42-char monster description truncates cleanly with ellipsis <= 73 mm.
        string monster = "这是一个超过四十个汉字的超长工业电气控制柜设备部件说明用于验证单行截断保护机制";
        string fitted = FitTextToSingleLineWidth(monster, 73.0, 1.50);
        Check(fitted.EndsWith("…"), "monster description must truncate with ellipsis");
        Check(fitted.IndexOf('\n') < 0, "fitted legend description must stay single-line");
        Check(EstimateTextWidthMm(fitted, 1.50) <= 73.0 + 1e-6, "fitted description must fit <= 73 mm");
    }
}
"""


if __name__ == "__main__":
    unittest.main()

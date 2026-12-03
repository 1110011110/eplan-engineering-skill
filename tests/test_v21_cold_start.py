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
        fields = sorted(form.findall("O52"), key=x_position)
        self.assertEqual([(node.get("A941"), node.get("A943")) for node in fields],
                         [("20450", "20000"), ("20008", "20063"), ("20011", "20063"), ("22002", "117")])
        self.assertEqual([x_position(node) for node in fields], [21.5, 25.5, 55.5, 117.5])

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
                         "c0fe038bc1d9b2c1f081fc6c613c09d2a896e46b82905c0fc37a297448bef213")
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
                                                  "HasMacroVariant",
                                                  "AddArticleDimensions", "MissingArticleMetadata", "ArticleMetadataMatches"),
            "EplanProjectCli.Deliverables.cs": ("IsInCabinetFace",),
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
}
"""


if __name__ == "__main__":
    unittest.main()

"""Public workflow contracts shared by the skill entry point and its reference guides."""
from pathlib import Path
import re
import shlex
import unittest


ROOT = Path(__file__).resolve().parents[1]
SKILL = "SKILL.md"
PARTS = "references/03-dataportal-sync.md"
WORKFLOW = "references/04-native-workflow-and-qa.md"
BUILDER = "examples/r05-full-reference-builder.cs"
RESOLVER = "scripts/resolve_parts.py"


def read(document):
    return (ROOT / document).read_text(encoding="utf-8")


def linked_paths(document):
    # Check which tool the document routes to. privacy_audit checks whether each link resolves.
    return {(ROOT / document).parent.joinpath(target).resolve()
            for target in re.findall(r"\]\(([^()\s#]+)(?:#[^()\s]+)?\)", read(document))
            if "://" not in target}


def sections(document):
    return [re.sub(r"[\s`*]+", "", section)
            for section in re.split(r"(?m)^#{1,6}\s+", read(document))]


class SkillWorkflowContractTests(unittest.TestCase):
    def assert_in_one_section(self, document, *patterns):
        self.assertTrue(any(all(re.search(pattern, section, flags=re.I) for pattern in patterns)
                            for section in sections(document)),
                        f"{document} must explain these together: {patterns}")

    def test_skill_md_stays_concise_and_memorable(self):
        raw = (ROOT / SKILL).read_bytes()
        lines = raw.decode("utf-8").splitlines()
        self.assertLessEqual(len(lines), 95, f"SKILL.md has {len(lines)} lines (limit: 95)")
        self.assertLessEqual(len(raw), 9500, f"SKILL.md has {len(raw)} UTF-8 bytes (limit: 9500)")

    def test_parts_resolution_order_and_strict_missing_part_policy(self):
        for document in (SKILL, PARTS):
            with self.subTest(document=document):
                self.assertIn(ROOT / RESOLVER, linked_paths(document))
                self.assert_in_one_section(document, r"resolve_parts\.py", "(?:唯一|第一|统一)(?:解析)?入口",
                                           r"\.alk", r"\.adb",
                                           r"local_db.*dataportal.*procedural_2d", r"RT=6",
                                           r"resolved-parts\.json", r"100[%％]|逐件.*闭合|全部.*闭合")
                self.assert_in_one_section(document, "模糊", "未命中|查无|未找到", "损坏|失效|断链",
                                           "只读.*?官方.*?--check-2d.*?纯(?:净)?矢量", r"RT=6", r"\.ema")
                self.assert_in_one_section(document, "禁|不得|不能|不可|切勿", r"PartNr", r"LoadFromMasterdata",
                                           r"断链|失效|丢失", r"JPG|JPEG")
                self.assert_in_one_section(
                    document,
                    r"needs_user_decision",
                    r"MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED",
                    r"--user-approved-procedural",
                    r"--allow-procedural-fallback",
                    r"(?:退出码|返回).*?3",
                    r"停下|停止|暂停",
                    r"询问用户|问用户",
                    r"(?:严禁|禁止).*?静默降级",
                    r"(?:授权|同意).*?procedural_2d",
                )

    def test_resolver_invocations_match_cli_arguments(self):
        commands = [shlex.split(line.strip().strip("`"))
                    for line in read(PARTS).splitlines()
                    if line.lstrip().lstrip("`").startswith(f"python {RESOLVER} ")]
        for args in (
            ["--query", "NXM-125S/3300", "NXC-50", "--output", "resolved-parts.json"],
            ["--workbook", "intake.xlsx", "--output", "resolved-parts.json", "--region", "cn",
             "--macro-out-dir", "macros_2d"],
            ["--workbook", "intake.xlsx", "--output", "resolved-parts.json", "--region", "cn",
             "--macro-out-dir", "macros_2d", "--user-approved-procedural"],
        ):
            with self.subTest(arguments=args):
                self.assertIn(["python", RESOLVER, *args], commands)
        self.assertIn("--check-2d", read(PARTS))

    def test_full_builder_and_visual_reference_are_routed_from_skill(self):
        paths = linked_paths(SKILL)
        self.assertIn(ROOT / BUILDER, paths)
        self.assertIn(ROOT / "examples/r05-reference/README.md", paths)
        pages = (10, 20, 50, 105, 150, 800)
        self.assert_in_one_section(SKILL, "R05FullReferenceBuilder",
                                   *(rf"/{page}(?!\d)" for page in pages))

    def test_design_review_limits_pending_fields_and_requires_native_deliverables(self):
        self.assert_in_one_section(SKILL, "design-review", "待核", "电气参数", "线长|电缆长度",
                                   "订货号", "仅|限于|只[能可许]")
        self.assert_in_one_section(SKILL, "design-review", "封面", "目录", "BOM|部件汇总",
                                   "90[%％]", r"release_gate(?:\.py)?", "改名|更名")
        self.assert_in_one_section(SKILL, "位置预留", "禁|不得|不能|不可", r"resolve_parts\.py", r"G\.Rectangle")

    def test_independent_visual_repair_loop(self):
        for document in (SKILL, WORKFLOW):
            with self.subTest(document=document):
                self.assert_in_one_section(document, "独立", "逐页", "高清PNG", "纯文本", "--redline-dir",
                                           "坐标", "原厂", "归零|清零|为0")
                self.assert_in_one_section(document, "三相|多相", "叠字|重叠", "触点映像",
                                           "端子排", "20450", "行号|清单行", "空框")

    def test_anti_early_stop_and_final_receipt_png_signoff(self):
        for document in (SKILL, WORKFLOW):
            with self.subTest(document=document):
                self.assert_in_one_section(
                    document,
                    "反早停闭环",
                    "决策门",
                    r"release_gate\.py",
                    "退出码.*?0",
                    "PNG",
                    "严禁.*?中途收尾",
                )
                self.assert_in_one_section(
                    document,
                    r"release_gate\.py",
                    "高清PNG.*?页数",
                    "签核",
                    "--redline-dir",
                    "JSON",
                )

    def test_resolver_fuzzy_retry_and_cli_flag_clarity(self):
        for document in (SKILL, PARTS):
            with self.subTest(document=document):
                self.assert_in_one_section(
                    document,
                    "多级模糊",
                    "localFuzzyCandidates",
                    "warnings",
                    "--parts-db",
                    "裸型号|系列码",
                    r"resolve_parts\.py.*?--user-approved-procedural",
                    r"build-project-dsl.*?--allow-procedural-fallback",
                )
        for document in (SKILL, WORKFLOW, "references/07-dsl-circuit-blocks.md"):
            with self.subTest(document=document):
                text = read(document)
                self.assertIn("check_blueprint.py", text)
                self.assertIn("project-blueprint.json", text)
                self.assertIn("project-spec.json", text)
                self.assertIn("--resolved-parts", text)
                self.assertIn("--macro-dir", text)
        dsl_guide = read("references/07-dsl-circuit-blocks.md")
        for field in (
            "resolvedPartsPath",
            "macroDirectory",
            "fallbackMacroPath",
            "fallbackAnchorsJsonPath",
            "supplyMacroPath",
            "driveMacroPath",
        ):
            self.assertIn(field, dsl_guide, field)

    def test_docs_config_filename_and_macro_fallback_preconditions(self):
        for doc in ("README.md", "README_EN.md", "references/06-config-and-sync.md"):
            text = read(doc)
            self.assertNotIn("engineering-config.local.json", text, doc)
            self.assertIn(".eplan-skill.local.json", text, doc)
        for doc in ("README.md", "README_EN.md"):
            text = read(doc)
            self.assertIn("-ExecutionPolicy Bypass", text, doc)
            self.assertIn("--eplan-check eplan-check.json", text, doc)
        self.assertIn("AddBreaker", read("references/01-drawing-standards.md"))
        self.assertIn("eplan-check.json", read(WORKFLOW))
        self.assertIn("countsBySeverity.Error", read(WORKFLOW))
        for doc in (
            "references/05-eplan-api-playbook.md",
            "references/06-config-and-sync.md",
            "references/08-symbol-cheatsheet-and-starter-bom.md",
        ):
            text = read(doc)
            self.assertIn("needs_user_decision", text, doc)
            self.assertIn("明确授权", text, doc)
        overrides_text = read("templates/project-standard-overrides.example.json")
        self.assertIn("420", overrides_text)
        self.assertIn("297", overrides_text)
        self.assertIn("coordinateSpaceNote", overrides_text)

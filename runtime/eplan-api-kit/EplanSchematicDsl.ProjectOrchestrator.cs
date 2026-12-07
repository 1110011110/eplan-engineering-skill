using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.HEServices;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        /// <summary>
        /// Options controlling zero-C# declarative project orchestration from a JSON blueprint.
        /// </summary>
        public sealed class ProjectBlueprintBuildOptions
        {
            public ProjectBlueprintBuildOptions()
            {
                RunStandardReports = false;
                ThrowOnUnpairedInterruptions = false;
                AllowProceduralFallback = false;
                DeferReportsToPostCommit = false;
            }

            public string ResolvedPartsPath { get; set; }
            public string MacroDirectory { get; set; }
            public string BaseDirectory { get; set; }
            public bool RunStandardReports { get; set; }
            public bool ThrowOnUnpairedInterruptions { get; set; }
            public bool AllowProceduralFallback { get; set; }
            public bool DeferReportsToPostCommit { get; set; }
        }

        /// <summary>
        /// Pure-data summary returned by <see cref="BuildProjectFromBlueprintJson"/> and
        /// <see cref="BuildProjectFromBlueprintFile"/>.
        /// </summary>
        public sealed class ProjectBlueprintBuildResult
        {
            public ProjectBlueprintBuildResult()
            {
                PagesCreated = new string[0];
                ExecutedStages = new string[0];
                NeedsUserDecisionParts = new string[0];
            }

            public bool Passed { get; set; }
            public string Plant { get; set; }
            public string Frame { get; set; }
            public string[] PagesCreated { get; set; }
            public int HydratedArticles { get; set; }
            public int NeedsUserDecisionCount { get; set; }
            public string[] NeedsUserDecisionParts { get; set; }
            public string[] ExecutedStages { get; set; }
            public InterruptionBalanceReport BalanceSummary { get; set; }
            public StandardReportsResult ReportSummary { get; set; }
            public int CoreCount { get; set; }
        }

        /// <summary>
        /// Offline validation and stage-planning report returned by <see cref="ValidateBlueprintJson"/>.
        /// </summary>
        public sealed class BlueprintValidationResult
        {
            public BlueprintValidationResult()
            {
                PlannedStages = new string[0];
                Errors = new string[0];
                Warnings = new string[0];
            }

            public bool Valid { get; set; }
            public int SchemaVersion { get; set; }
            public string Plant { get; set; }
            public string Location { get; set; }
            public string FieldLocation { get; set; }
            public string Frame { get; set; }
            public string[] PlannedStages { get; set; }
            public string[] Errors { get; set; }
            public string[] Warnings { get; set; }
            public int ArticleCount { get; set; }
            public int DriveCount { get; set; }
            public int PlcStationCount { get; set; }
            public int FieldMechanismCount { get; set; }
        }

        /// <summary>
        /// Validates a declarative <c>schemaVersion: 1</c> project blueprint JSON payload offline
        /// without requiring an open EPLAN project, returning the planned stage sequence and diagnostics.
        /// </summary>
        public static BlueprintValidationResult ValidateBlueprintJson(string jsonText)
        {
            return ProjectOrchestratorCore.ValidateJson(jsonText);
        }

        /// <summary>
        /// Orchestrates all enabled DSL constructors in canonical engineering order directly from
        /// a declarative <c>schemaVersion: 1</c> JSON blueprint (zero custom C# required).
        /// </summary>
        public static ProjectBlueprintBuildResult BuildProjectFromBlueprintJson(
            Project project,
            string jsonText,
            ProjectBlueprintBuildOptions options = null)
        {
            return ProjectOrchestratorCore.BuildFromJson(project, jsonText, options);
        }

        /// <summary>
        /// Reads a UTF-8 JSON blueprint file from disk and builds the native EPLAN project,
        /// resolving relative asset/parts paths against the blueprint file directory unless overridden.
        /// </summary>
        public static ProjectBlueprintBuildResult BuildProjectFromBlueprintFile(
            Project project,
            string blueprintPath,
            ProjectBlueprintBuildOptions options = null)
        {
            if (String.IsNullOrWhiteSpace(blueprintPath))
                throw new ArgumentException("Blueprint file path is required.", "blueprintPath");
            string fullPath = Path.GetFullPath(blueprintPath.Trim());
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("Blueprint file was not found: " + fullPath, fullPath);

            var effective = new ProjectBlueprintBuildOptions
            {
                ResolvedPartsPath = options != null ? options.ResolvedPartsPath : null,
                MacroDirectory = options != null ? options.MacroDirectory : null,
                BaseDirectory = options != null && !String.IsNullOrWhiteSpace(options.BaseDirectory)
                    ? options.BaseDirectory
                    : Path.GetDirectoryName(fullPath),
                RunStandardReports = options != null && options.RunStandardReports,
                ThrowOnUnpairedInterruptions = options != null && options.ThrowOnUnpairedInterruptions,
                AllowProceduralFallback = options != null && options.AllowProceduralFallback,
                DeferReportsToPostCommit = options != null && options.DeferReportsToPostCommit
            };

            string jsonText = File.ReadAllText(fullPath, Encoding.UTF8);
            return ProjectOrchestratorCore.BuildFromJson(project, jsonText, effective);
        }

        /// <summary>
        /// Executes deferred Stage 17 standard reports post-commit (after <c>Generate.Connections</c>)
        /// against committed, fully connected project data and reconciles the build result summary.
        /// </summary>
        public static StandardReportsResult ExecuteDeferredStandardReports(
            Project project,
            string blueprintPath,
            ProjectBlueprintBuildOptions options = null,
            ProjectBlueprintBuildResult result = null)
        {
            return ProjectOrchestratorCore.ExecuteDeferredReportsFromFile(project, blueprintPath, options, result);
        }

        static partial void AutoBalanceInterruptionsHook(Project project, bool throwOnUnpaired, ref bool handled)
        {
            ProjectOrchestratorCore.RunAutoBalanceHook(project, throwOnUnpaired, ref handled);
        }

        static partial void ClearInterruptionStarRegistryHook(Project project)
        {
            ClearInterruptionStarRegistry(project);
        }

        private static class ProjectOrchestratorCore
        {
            private const int SupportedSchemaVersion = 1;
            private const string DefaultFrame = "STANDARD_IEC_A4_LANDSCAPE";

            private static readonly HashSet<string> AllowedTopLevelKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "schemaVersion",
                "project",
                "metadata",
                "notes",
                "unresolvedItems",
                "hydrate",
                "overview",
                "routingOverview",
                "acInlets",
                "acFeeders",
                "interCabinetFeeders",
                "dcPowerTree",
                "cabinetUtilities",
                "drives",
                "harnesses",
                "plcRacks",
                "network",
                "plcStations",
                "fieldMechanisms",
                "fieldLoops",
                "safety",
                "operatorDoors",
                "plcIpOverview",
                "panels",
                "autoPanels",
                "finish",
                "reports"
            };

            private static readonly string[] DiOnlyModulePrefixes = new string[]
            {
                "6ES7131", "6ES7221", "6ES7321", "6ES7521", "6ES7141",
                "1756-IB", "1756-IA", "1769-IQ", "1734-IB",
                "NX-ID", "CJ1W-ID"
            };

            private static readonly string[] DoOnlyModulePrefixes = new string[]
            {
                "6ES7132", "6ES7222", "6ES7322", "6ES7522", "6ES7142",
                "1756-OB", "1756-OW", "1769-OB", "1734-OB",
                "NX-OD", "CJ1W-OD"
            };

            private static readonly Regex MixedIoDescriptionRegex = new Regex(
                @"\b(?:CPU|SM\s*1223|DI\s*/\s*D[OQ]|D[OQ]\s*/\s*DI|MIXED)\b|混合|输入\s*/\s*输出|输入输出",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private static readonly Regex DiDescriptionRegex = new Regex(
                @"\bDI(?:\d+|\b)|数字量输入|数字输入|Digital\s+Input",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private static readonly Regex DoDescriptionRegex = new Regex(
                @"\bD[OQ](?:\d+|\b)|数字量输出|数字输出|Digital\s+Output",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private static readonly Regex AnalogDescriptionRegex = new Regex(
                @"\bA[IOQ](?:\d+|\b)|模拟量|Analog",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private sealed class TagPartBinding
            {
                public string FullTag;
                public string PartNumber;
                public string Variant;
                public string StagePath;
            }

            private sealed class ProjectDefaults
            {
                public string Plant;
                public string Location;
                public string FieldLocation;
                public string Frame;
                public PointD BottomLeft;
                public PointD TopRight;
                public double GridMm;
                public string BaseDirectory;
                public string MacroDirectory;
                public string ResolvedPartsPath;
                public bool AllowProceduralFallback;
                public EplanApiToolkit.CableCoreMap CoreMap;
            }

            [ThreadStatic]
            private static InterruptionBalanceReport lastBalanceReport;

            internal static void RunAutoBalanceHook(Project project, bool throwOnUnpaired, ref bool handled)
            {
                var report = AutoBalanceInterruptionStars(project, new InterruptionBalanceOptions
                {
                    ThrowOnUnpaired = throwOnUnpaired
                });
                lastBalanceReport = report;
                handled = true;
            }

            // -----------------------------------------------------------------
            // Offline JSON validation and stage planning
            // -----------------------------------------------------------------

            internal static BlueprintValidationResult ValidateJson(string jsonText)
            {
                var result = new BlueprintValidationResult();
                var errors = new List<string>();
                var warnings = new List<string>();
                var stages = new List<string>();

                if (String.IsNullOrWhiteSpace(jsonText))
                {
                    errors.Add("Blueprint JSON text is empty.");
                    result.Errors = errors.ToArray();
                    return result;
                }

                IDictionary<string, object> root;
                string parseError;
                if (!TryParseRootObject(jsonText, out root, out parseError))
                {
                    errors.Add(parseError);
                    result.Errors = errors.ToArray();
                    return result;
                }

                foreach (string key in root.Keys)
                {
                    if (!AllowedTopLevelKeys.Contains(key))
                        errors.Add("Unknown top-level blueprint section: '" + key + "'.");
                }

                int schemaVersion;
                if (!TryGetInt(root, "schemaVersion", out schemaVersion))
                {
                    errors.Add("Missing required integer 'schemaVersion'.");
                }
                else
                {
                    result.SchemaVersion = schemaVersion;
                    if (schemaVersion != SupportedSchemaVersion)
                        errors.Add("Unsupported schemaVersion " + schemaVersion.ToString(CultureInfo.InvariantCulture) +
                            "; expected " + SupportedSchemaVersion.ToString(CultureInfo.InvariantCulture) + ".");
                }

                IDictionary<string, object> projectObj = GetDict(root, "project");
                if (projectObj == null)
                {
                    errors.Add("Missing required 'project' object.");
                }
                else
                {
                    string plant = GetString(projectObj, "plant");
                    string location = GetString(projectObj, "location");
                    string fieldLocation = GetString(projectObj, "fieldLocation") ?? "f01";
                    string frame = GetString(projectObj, "frame") ?? DefaultFrame;
                    result.Plant = plant;
                    result.Location = location;
                    result.FieldLocation = fieldLocation;
                    result.Frame = frame;

                    if (String.IsNullOrWhiteSpace(plant))
                        errors.Add("project.plant is required.");
                    else if (String.Equals(plant.Trim().TrimStart('='), "COMMON", StringComparison.OrdinalIgnoreCase))
                        errors.Add("project.plant must not use the disallowed COMMON placeholder.");

                    double gridMm;
                    if (TryGetDouble(projectObj, "gridMm", out gridMm) && (!(gridMm > 0.0) || Double.IsInfinity(gridMm)))
                        errors.Add("project.gridMm must be a positive finite number.");

                    PointD bl, tr;
                    bool hasBl = TryGetPoint(projectObj, "bottomLeft", out bl);
                    bool hasTr = TryGetPoint(projectObj, "topRight", out tr);
                    if (HasKey(projectObj, "bottomLeft") && !hasBl)
                        errors.Add("project.bottomLeft must be a finite [x, y] pair or {x, y} object.");
                    if (HasKey(projectObj, "topRight") && !hasTr)
                        errors.Add("project.topRight must be a finite [x, y] pair or {x, y} object.");
                    if (hasBl && hasTr && (!(tr.X > bl.X) || !(tr.Y > bl.Y)))
                        errors.Add("project.topRight must be strictly greater than project.bottomLeft.");
                }

                // Count and validate sections in canonical order 1..17
                IDictionary<string, object> hydrateObj = GetDict(root, "hydrate");
                IList projectArticles = projectObj != null ? GetList(projectObj, "articles") : null;
                IList hydrateArticles = hydrateObj != null ? GetList(hydrateObj, "articles") : null;
                int articleCount = (projectArticles != null ? projectArticles.Count : 0) +
                    (hydrateArticles != null ? hydrateArticles.Count : 0);
                result.ArticleCount = articleCount;

                if (HasKey(root, "hydrate") && hydrateObj == null && GetRaw(root, "hydrate") != null)
                    errors.Add("'hydrate' must be a JSON object.");
                if (projectObj != null && HasKey(projectObj, "articles") && projectArticles == null && GetRaw(projectObj, "articles") != null)
                    errors.Add("'project.articles' must be a JSON array.");

                bool hasHydrate = articleCount > 0 ||
                    !String.IsNullOrWhiteSpace(GetString(projectObj, "resolvedPartsPath")) ||
                    !String.IsNullOrWhiteSpace(GetString(hydrateObj, "resolvedPartsPath"));
                if (hasHydrate)
                    stages.Add("hydrate");

                ValidateOptionalObjectStage(root, "overview", stages, errors);
                ValidateOptionalArrayOrObjectStage(root, "routingOverview", stages, errors, ValidateRoutingOverviewSection);
                ValidateOptionalArrayOrObjectStage(root, "acInlets", stages, errors, ValidateAcInletItem);
                ValidateOptionalArrayOrObjectStage(root, "acFeeders", stages, errors, ValidateAcFeederItem);
                ValidateOptionalArrayOrObjectStage(root, "interCabinetFeeders", stages, errors, ValidateInterCabinetFeedBatch);
                ValidateOptionalObjectStage(root, "dcPowerTree", stages, errors, ValidateDcPowerTreeSection);
                ValidateOptionalObjectStage(root, "cabinetUtilities", stages, errors);

                int driveCount = 0;
                ValidateOptionalArrayOrObjectStage(root, "drives", stages, errors, delegate(IDictionary<string, object> batch, string path, List<string> errs)
                {
                    driveCount += ValidateDriveBatch(batch, path, errs);
                });
                result.DriveCount = driveCount;

                ValidateOptionalObjectStage(root, "harnesses", stages, errors);
                ValidateOptionalObjectStage(root, "plcRacks", stages, errors, ValidatePlcRackSection);
                ValidateOptionalArrayOrObjectStage(root, "network", stages, errors, ValidateNetworkSection);

                int plcStationCount = 0;
                ValidateOptionalArrayOrObjectStage(root, "plcStations", stages, errors, delegate(IDictionary<string, object> station, string path, List<string> errs)
                {
                    plcStationCount++;
                    ValidatePlcStation(station, path, errs);
                });
                result.PlcStationCount = plcStationCount;

                int mechCount = 0;
                ValidateOptionalArrayOrObjectStage(root, "fieldMechanisms", stages, errors, delegate(IDictionary<string, object> batch, string path, List<string> errs)
                {
                    mechCount += ValidateFieldMechanismBatch(batch, path, errs);
                });
                result.FieldMechanismCount = mechCount;

                ValidateOptionalArrayOrObjectStage(root, "fieldLoops", stages, errors, ValidateFieldLoopBatch);
                ValidateOptionalArrayOrObjectStage(root, "safety", stages, errors, ValidateSafetySection);
                ValidateOptionalArrayOrObjectStage(root, "operatorDoors", stages, errors, ValidateOperatorDoorSection);
                ValidateOptionalArrayOrObjectStage(root, "plcIpOverview", stages, errors, ValidatePlcIpOverviewSection);

                // panels: enabled if panels object/array is present (and not enabled=false) or autoPanels == true
                bool panelsEnabled = IsPanelsEnabled(root, projectObj, errors);
                if (panelsEnabled)
                    stages.Add("panels");

                // finish: enabled by default unless finish.enabled == false
                IDictionary<string, object> finishObj = GetDict(root, "finish");
                if (HasKey(root, "finish") && finishObj == null && GetRaw(root, "finish") != null)
                    errors.Add("'finish' must be a JSON object.");
                bool finishEnabled = finishObj == null || GetBool(finishObj, "enabled", true);
                if (finishEnabled)
                    stages.Add("finish");

                // reports: enabled when reports section is present and enabled != false
                IDictionary<string, object> reportsObj = GetDict(root, "reports");
                if (HasKey(root, "reports") && reportsObj == null && GetRaw(root, "reports") != null)
                    errors.Add("'reports' must be a JSON object.");
                if (reportsObj != null && GetBool(reportsObj, "enabled", true))
                    stages.Add("reports");

                // Cross-stage semantic validation: reject duplicate full device tags bound to conflicting part numbers.
                ValidateCrossStageDeviceTagParts(root, projectObj, errors);

                IList unresolved = GetList(root, "unresolvedItems");
                if (unresolved != null && unresolved.Count > 0)
                    warnings.Add("Blueprint contains " + unresolved.Count.ToString(CultureInfo.InvariantCulture) + " unresolved item(s).");

                result.PlannedStages = stages.ToArray();
                result.Errors = errors.ToArray();
                result.Warnings = warnings.ToArray();
                result.Valid = errors.Count == 0;
                return result;
            }

            private static void ValidateOptionalObjectStage(
                IDictionary<string, object> root,
                string key,
                List<string> stages,
                List<string> errors,
                Action<IDictionary<string, object>, string, List<string>> extraCheck = null)
            {
                object raw = GetRaw(root, key);
                if (raw == null) return;
                var dict = raw as IDictionary<string, object>;
                if (dict == null)
                {
                    errors.Add("'" + key + "' must be a JSON object.");
                    return;
                }
                if (!GetBool(dict, "enabled", true)) return;
                stages.Add(key);
                if (extraCheck != null)
                    extraCheck(dict, key, errors);
            }

            private static void ValidateOptionalArrayOrObjectStage(
                IDictionary<string, object> root,
                string key,
                List<string> stages,
                List<string> errors,
                Action<IDictionary<string, object>, string, List<string>> itemValidator)
            {
                object raw = GetRaw(root, key);
                if (raw == null) return;
                var list = raw as IList;
                if (list != null)
                {
                    if (list.Count == 0) return;
                    stages.Add(key);
                    for (int i = 0; i < list.Count; i++)
                    {
                        var item = list[i] as IDictionary<string, object>;
                        if (item == null)
                        {
                            errors.Add(key + "[" + i.ToString(CultureInfo.InvariantCulture) + "] must be a JSON object.");
                            continue;
                        }
                        if (itemValidator != null)
                            itemValidator(item, key + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", errors);
                    }
                    return;
                }
                var dict = raw as IDictionary<string, object>;
                if (dict == null)
                {
                    errors.Add("'" + key + "' must be a JSON object or array of objects.");
                    return;
                }
                if (!GetBool(dict, "enabled", true)) return;
                stages.Add(key);
                if (itemValidator != null)
                    itemValidator(dict, key, errors);
            }

            private static bool IsPanelsEnabled(
                IDictionary<string, object> root,
                IDictionary<string, object> projectObj,
                List<string> errors)
            {
                object rawPanels = GetRaw(root, "panels");
                if (rawPanels != null)
                {
                    var dict = rawPanels as IDictionary<string, object>;
                    if (dict != null)
                        return GetBool(dict, "enabled", true);
                    var list = rawPanels as IList;
                    if (list != null)
                        return list.Count > 0;
                    if (rawPanels is bool)
                        return (bool)rawPanels;
                    errors.Add("'panels' must be a JSON object, array, or boolean.");
                    return false;
                }
                if (GetBool(root, "autoPanels", false))
                    return true;
                if (projectObj != null && GetBool(projectObj, "autoPanels", false))
                    return true;
                return false;
            }

            private static void ValidateAcInletItem(IDictionary<string, object> item, string path, List<string> errors)
            {
                IDictionary<string, object> cfg = GetDict(item, "config") ?? item;
                string sys = GetString(cfg, "system");
                if (sys != null)
                {
                    AcInletSystem parsed;
                    if (!TryParseEnum<AcInletSystem>(sys, out parsed))
                        errors.Add(path + ".system has unknown AcInletSystem value '" + sys + "'.");
                }
                string layoutStyle = GetString(cfg, "layoutStyle");
                if (layoutStyle != null)
                {
                    AcInletLayoutStyle parsedStyle;
                    if (!TryParseEnum<AcInletLayoutStyle>(layoutStyle, out parsedStyle))
                        errors.Add(path + ".layoutStyle has unknown AcInletLayoutStyle value '" + layoutStyle + "'.");
                }
            }

            private static void ValidateDcPowerTreeSection(IDictionary<string, object> section, string path, List<string> errors)
            {
                IList supplies = GetList(section, "supplies");
                if (supplies == null) return;
                for (int i = 0; i < supplies.Count; i++)
                {
                    var s = supplies[i] as IDictionary<string, object>;
                    if (s == null) continue;
                    IDictionary<string, object> comb = GetDict(s, "comb") ?? s;
                    string layoutStyle = GetString(comb, "layoutStyle");
                    if (layoutStyle != null)
                    {
                        PowerCombLayoutStyle parsedStyle;
                        if (!TryParseEnum<PowerCombLayoutStyle>(layoutStyle, out parsedStyle))
                            errors.Add(path + ".supplies[" + i.ToString(CultureInfo.InvariantCulture) +
                                "].comb.layoutStyle has unknown PowerCombLayoutStyle value '" + layoutStyle + "'.");
                    }
                }
            }

            private static void ValidateAcFeederItem(IDictionary<string, object> item, string path, List<string> errors)
            {
                IList branches = GetList(item, "branches");
                if (branches == null || branches.Count == 0)
                    errors.Add(path + ".branches must be a non-empty array.");
            }

            private static int ValidateDriveBatch(IDictionary<string, object> batch, string path, List<string> errors)
            {
                IList entries = GetList(batch, "entries");
                if (entries == null)
                {
                    errors.Add(path + ".entries must be a JSON array.");
                    return 0;
                }
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i] as IDictionary<string, object>;
                    if (entry == null)
                    {
                        errors.Add(path + ".entries[" + i.ToString(CultureInfo.InvariantCulture) + "] must be an object.");
                        continue;
                    }
                    string kindText = GetString(entry, "kind");
                    DriveKind kind;
                    if (String.IsNullOrWhiteSpace(kindText) || !TryParseEnum<DriveKind>(kindText, out kind))
                    {
                        errors.Add(path + ".entries[" + i.ToString(CultureInfo.InvariantCulture) + "].kind is invalid: '" + (kindText ?? "") + "'.");
                    }
                }
                return entries.Count;
            }

            private static void ValidatePlcRackSection(IDictionary<string, object> section, string path, List<string> errors)
            {
                IList stations = GetList(section, "stations");
                if (stations == null) return;
                for (int i = 0; i < stations.Count; i++)
                {
                    var st = stations[i] as IDictionary<string, object>;
                    if (st == null) continue;
                    IList slots = GetList(st, "slots");
                    if (slots == null) continue;
                    for (int s = 0; s < slots.Count; s++)
                    {
                        var slot = slots[s] as IDictionary<string, object>;
                        if (slot == null) continue;
                        string bu = GetString(slot, "baseUnitKind");
                        RackBaseUnitKind kind;
                        if (bu != null && !TryParseEnum<RackBaseUnitKind>(bu, out kind))
                            errors.Add(path + ".stations[" + i + "].slots[" + s + "].baseUnitKind is invalid: '" + bu + "'.");
                    }
                }
            }

            private static void ValidateNetworkSection(IDictionary<string, object> section, string path, List<string> errors)
            {
                IList trunks = GetList(section, "trunks");
                if (trunks != null)
                {
                    for (int i = 0; i < trunks.Count; i++)
                    {
                        var trunk = trunks[i] as IDictionary<string, object>;
                        if (trunk == null) continue;
                        string medium = GetString(trunk, "medium");
                        BackboneMedium parsed;
                        if (medium != null && !TryParseEnum<BackboneMedium>(medium, out parsed))
                            errors.Add(path + ".trunks[" + i + "].medium is invalid: '" + medium + "'.");
                    }
                }
            }

            private static void ValidatePlcStation(IDictionary<string, object> station, string path, List<string> errors)
            {
                bool allowMixedIoOverride = GetBool(station, "allowMixedIoOverride", false);
                HashSet<PlcChannelRole> explicitAllowedRoles = null;
                IList allowedRolesRaw = GetList(station, "allowedRoles");
                if (allowedRolesRaw != null)
                {
                    explicitAllowedRoles = new HashSet<PlcChannelRole>();
                    for (int r = 0; r < allowedRolesRaw.Count; r++)
                    {
                        string roleStr = allowedRolesRaw[r] as string;
                        PlcChannelRole parsedAllowed;
                        if (String.IsNullOrWhiteSpace(roleStr) || !TryParseEnum<PlcChannelRole>(roleStr, out parsedAllowed))
                            errors.Add(path + ".allowedRoles[" + r.ToString(CultureInfo.InvariantCulture) + "] is invalid: '" + (roleStr ?? "") + "'.");
                        else
                            explicitAllowedRoles.Add(parsedAllowed);
                    }
                }

                string plcPart = GetString(station, "plcPartNumber");
                string plcDesc = GetString(station, "plcDescription");
                string moduleDirection = InferPlcModuleIoDirection(plcPart, plcDesc);
                string moduleLabel = !String.IsNullOrWhiteSpace(plcPart)
                    ? plcPart
                    : (!String.IsNullOrWhiteSpace(plcDesc) ? plcDesc : (GetString(station, "plcTag") ?? "PLC"));

                IList channels = GetList(station, "channels");
                if (channels != null)
                {
                    for (int i = 0; i < channels.Count; i++)
                    {
                        var ch = channels[i] as IDictionary<string, object>;
                        if (ch == null) continue;
                        string roleText = GetString(ch, "role");
                        PlcChannelRole role = PlcChannelRole.DigitalInput;
                        bool roleValid = true;
                        if (roleText != null && !TryParseEnum<PlcChannelRole>(roleText, out role))
                        {
                            errors.Add(path + ".channels[" + i + "].role is invalid: '" + roleText + "'.");
                            roleValid = false;
                        }
                        if (roleValid && !allowMixedIoOverride)
                        {
                            if (explicitAllowedRoles != null && explicitAllowedRoles.Count > 0 &&
                                !explicitAllowedRoles.Contains(role))
                            {
                                errors.Add("PLC_MODULE_ROLE_MISMATCH: " + path + ".channels[" + i + "] declares role '" +
                                    role.ToString() + "' which is outside allowedRoles on '" + moduleLabel +
                                    "'. Set allowMixedIoOverride=true to override.");
                            }
                            else if (String.Equals(moduleDirection, "DI_ONLY", StringComparison.Ordinal) &&
                                role == PlcChannelRole.DigitalOutput)
                            {
                                errors.Add("PLC_MODULE_ROLE_MISMATCH: " + path + ".channels[" + i +
                                    "] declares DigitalOutput on DI-only PLC module '" + moduleLabel +
                                    "'. Move DO channels to a DO/mixed module or set allowMixedIoOverride=true.");
                            }
                            else if (String.Equals(moduleDirection, "DO_ONLY", StringComparison.Ordinal) &&
                                role == PlcChannelRole.DigitalInput)
                            {
                                errors.Add("PLC_MODULE_ROLE_MISMATCH: " + path + ".channels[" + i +
                                    "] declares DigitalInput on DO-only PLC module '" + moduleLabel +
                                    "'. Move DI channels to a DI/mixed module or set allowMixedIoOverride=true.");
                            }
                        }
                        string fieldKindText = GetString(ch, "fieldKind");
                        PlcFieldDeviceKind fk;
                        if (fieldKindText != null && !TryParseEnum<PlcFieldDeviceKind>(fieldKindText, out fk))
                            errors.Add(path + ".channels[" + i + "].fieldKind is invalid: '" + fieldKindText + "'.");
                        string analogText = GetString(ch, "analogKind");
                        AnalogSignalKind ak;
                        if (analogText != null && !TryParseEnum<AnalogSignalKind>(analogText, out ak))
                            errors.Add(path + ".channels[" + i + "].analogKind is invalid: '" + analogText + "'.");
                    }
                }
                IList analog = GetList(station, "analogChannels");
                if (analog != null)
                {
                    for (int i = 0; i < analog.Count; i++)
                    {
                        var ch = analog[i] as IDictionary<string, object>;
                        if (ch == null) continue;
                        string kindText = GetString(ch, "signalKind");
                        AnalogSignalKind ak;
                        if (kindText != null && !TryParseEnum<AnalogSignalKind>(kindText, out ak))
                            errors.Add(path + ".analogChannels[" + i + "].signalKind is invalid: '" + kindText + "'.");
                    }
                }
            }

            private static string StripBrandPrefixForMatch(string partNumber)
            {
                if (String.IsNullOrWhiteSpace(partNumber)) return "";
                string trimmed = partNumber.Trim();
                int dot = trimmed.IndexOf('.');
                if (dot > 0 && dot < trimmed.Length - 1 && dot <= 6)
                {
                    string prefix = trimmed.Substring(0, dot);
                    bool lettersOnly = true;
                    for (int i = 0; i < prefix.Length; i++)
                    {
                        if (!Char.IsLetter(prefix[i])) { lettersOnly = false; break; }
                    }
                    if (lettersOnly)
                        return trimmed.Substring(dot + 1).Trim();
                }
                return trimmed;
            }

            private static string InferPlcModuleIoDirection(string plcPartNumber, string plcDescription)
            {
                string partClean = StripBrandPrefixForMatch(plcPartNumber).ToUpperInvariant();
                if (partClean.Length > 0)
                {
                    for (int i = 0; i < DiOnlyModulePrefixes.Length; i++)
                    {
                        if (partClean.StartsWith(DiOnlyModulePrefixes[i], StringComparison.OrdinalIgnoreCase))
                            return "DI_ONLY";
                    }
                    for (int i = 0; i < DoOnlyModulePrefixes.Length; i++)
                    {
                        if (partClean.StartsWith(DoOnlyModulePrefixes[i], StringComparison.OrdinalIgnoreCase))
                            return "DO_ONLY";
                    }
                }

                if (!String.IsNullOrWhiteSpace(plcDescription))
                {
                    string desc = plcDescription.Trim();
                    if (MixedIoDescriptionRegex.IsMatch(desc))
                        return null;
                    bool hasDi = DiDescriptionRegex.IsMatch(desc);
                    bool hasDo = DoDescriptionRegex.IsMatch(desc);
                    bool hasAnalog = AnalogDescriptionRegex.IsMatch(desc);
                    if (hasDi && !hasDo && !hasAnalog)
                        return "DI_ONLY";
                    if (hasDo && !hasDi && !hasAnalog)
                        return "DO_ONLY";
                }

                return null;
            }

            private static void ValidateIntArrayField(
                IDictionary<string, object> dict,
                string key,
                string path,
                List<string> errors)
            {
                if (dict == null || !HasKey(dict, key)) return;
                object raw = GetRaw(dict, key);
                if (raw == null) return;
                IList list = raw as IList;
                if (list == null)
                {
                    errors.Add(path + "." + key + " must be an array of integers.");
                    return;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    int dummy;
                    if (!TryConvertInt(list[i], out dummy))
                    {
                        string valText = list[i] == null ? "null" : Convert.ToString(list[i], CultureInfo.InvariantCulture);
                        errors.Add(path + "." + key + "[" + i.ToString(CultureInfo.InvariantCulture) +
                            "] must be an integer (got '" + valText + "').");
                    }
                }
            }

            private static int ValidateFieldMechanismBatch(IDictionary<string, object> batch, string path, List<string> errors)
            {
                IList entries = GetList(batch, "entries");
                if (entries == null)
                {
                    errors.Add(path + ".entries must be a JSON array.");
                    return 0;
                }
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i] as IDictionary<string, object>;
                    if (entry == null)
                    {
                        errors.Add(path + ".entries[" + i + "] must be an object.");
                        continue;
                    }
                    string entryPath = path + ".entries[" + i + "]";
                    string kindText = GetString(entry, "kind");
                    FieldMechanismKind kind;
                    if (String.IsNullOrWhiteSpace(kindText) || !TryParseEnum<FieldMechanismKind>(kindText, out kind))
                    {
                        errors.Add(entryPath + ".kind is invalid: '" + (kindText ?? "") + "'.");
                        continue;
                    }
                    if (kind == FieldMechanismKind.DoubleCoilCylinder)
                    {
                        var dcc = GetDict(entry, "doubleCoilCylinder") ?? entry;
                        ValidateIntArrayField(dcc, "sensorNativePinIndices", entryPath + ".doubleCoilCylinder", errors);
                    }
                    else if (kind == FieldMechanismKind.SingleCoilValve)
                    {
                        var scv = GetDict(entry, "singleCoilValve") ?? entry;
                        IList fb = GetList(scv, "feedbackSensors");
                        if (fb != null)
                        {
                            for (int f = 0; f < fb.Count; f++)
                            {
                                var fDict = fb[f] as IDictionary<string, object>;
                                if (fDict != null)
                                    ValidateIntArrayField(fDict, "nativePinIndices", entryPath + ".feedbackSensors[" + f + "]", errors);
                            }
                        }
                    }
                    else if (kind == FieldMechanismKind.SensorCluster)
                    {
                        var sc = GetDict(entry, "sensorCluster") ?? entry;
                        IList sensors = GetList(sc, "sensors");
                        if (sensors != null)
                        {
                            for (int s = 0; s < sensors.Count; s++)
                            {
                                var sDict = sensors[s] as IDictionary<string, object>;
                                if (sDict != null)
                                    ValidateIntArrayField(sDict, "nativePinIndices", entryPath + ".sensors[" + s + "]", errors);
                            }
                        }
                    }
                }
                return entries.Count;
            }

            private static void ValidateRoutingOverviewSection(IDictionary<string, object> section, string path, List<string> errors)
            {
                string pageTypeText = GetString(section, "pageType");
                DocumentType dt;
                if (pageTypeText != null && !TryParseEnum<DocumentType>(pageTypeText, out dt))
                    errors.Add(path + ".pageType is invalid: '" + pageTypeText + "'.");

                IList routes = GetList(section, "routes");
                if (routes != null)
                {
                    for (int i = 0; i < routes.Count; i++)
                    {
                        var r = routes[i] as IDictionary<string, object>;
                        if (r == null) continue;
                        string kindText = GetString(r, "kind");
                        RoutingPathKind pk;
                        if (kindText != null && !TryParseEnum<RoutingPathKind>(kindText, out pk))
                            errors.Add(path + ".routes[" + i + "].kind is invalid: '" + kindText + "'.");
                    }
                }

                IList legendRows = GetList(section, "legendRows");
                if (legendRows != null)
                {
                    for (int i = 0; i < legendRows.Count; i++)
                    {
                        var lr = legendRows[i] as IDictionary<string, object>;
                        if (lr == null) continue;
                        string lkText = GetString(lr, "lineKind");
                        RoutingLegendLineKind lk;
                        if (lkText != null && !TryParseEnum<RoutingLegendLineKind>(lkText, out lk))
                            errors.Add(path + ".legendRows[" + i + "].lineKind is invalid: '" + lkText + "'.");
                    }
                }
            }

            private static void ValidateInterCabinetFeedBatch(IDictionary<string, object> batch, string path, List<string> errors)
            {
                IList feeds = GetList(batch, "feeds");
                if (feeds == null || feeds.Count == 0)
                {
                    errors.Add(path + ".feeds must be a non-empty array.");
                    return;
                }
                for (int i = 0; i < feeds.Count; i++)
                {
                    var f = feeds[i] as IDictionary<string, object>;
                    if (f == null)
                    {
                        errors.Add(path + ".feeds[" + i + "] must be an object.");
                        continue;
                    }
                    string kindText = GetString(f, "kind");
                    InterCabinetFeedKind fk;
                    if (kindText != null && !TryParseEnum<InterCabinetFeedKind>(kindText, out fk))
                        errors.Add(path + ".feeds[" + i + "].kind is invalid: '" + kindText + "'.");
                }
            }

            private static void ValidateFieldLoopBatch(IDictionary<string, object> batch, string path, List<string> errors)
            {
                IList entries = GetList(batch, "entries");
                if (entries == null || entries.Count == 0)
                {
                    errors.Add(path + ".entries must be a non-empty JSON array.");
                    return;
                }
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i] as IDictionary<string, object>;
                    if (e == null)
                    {
                        errors.Add(path + ".entries[" + i + "] must be an object.");
                        continue;
                    }
                    string entryPath = path + ".entries[" + i + "]";
                    string kindText = GetString(e, "kind");
                    FieldLoopKind kind;
                    if (String.IsNullOrWhiteSpace(kindText) || !TryParseEnum<FieldLoopKind>(kindText, out kind))
                        errors.Add(entryPath + ".kind is invalid: '" + (kindText ?? "") + "'.");

                    string sideText = GetString(e, "outputSide");
                    FieldOutputSide side;
                    if (sideText != null && !TryParseEnum<FieldOutputSide>(sideText, out side))
                        errors.Add(entryPath + ".outputSide is invalid: '" + sideText + "'.");

                    string soText = GetString(e, "sensorOutput");
                    SensorOutput so;
                    if (soText != null && !TryParseEnum<SensorOutput>(soText, out so))
                        errors.Add(entryPath + ".sensorOutput is invalid: '" + soText + "'.");

                    string bcText = GetString(e, "buttonContact");
                    ButtonDiContact bc;
                    if (bcText != null && !TryParseEnum<ButtonDiContact>(bcText, out bc))
                        errors.Add(entryPath + ".buttonContact is invalid: '" + bcText + "'.");

                    ValidateIntArrayField(e, "sensorNativePinIndices", entryPath, errors);
                }
            }

            private static void ValidatePlcIpOverviewSection(IDictionary<string, object> section, string path, List<string> errors)
            {
                string pageTypeText = GetString(section, "pageType");
                DocumentType dt;
                if (pageTypeText != null && !TryParseEnum<DocumentType>(pageTypeText, out dt))
                    errors.Add(path + ".pageType is invalid: '" + pageTypeText + "'.");
            }

            private static void ValidateCrossStageDeviceTagParts(
                IDictionary<string, object> root,
                IDictionary<string, object> projectObj,
                List<string> errors)
            {
                string defPlant = projectObj != null ? (GetString(projectObj, "plant") ?? "").Trim().TrimStart('=') : "";
                string defLoc = projectObj != null ? (GetString(projectObj, "location") ?? "c01").Trim().TrimStart('+') : "c01";
                string defFieldLoc = projectObj != null ? (GetString(projectObj, "fieldLocation") ?? "f01").Trim().TrimStart('+') : "f01";

                var table = new Dictionary<string, TagPartBinding>(StringComparer.OrdinalIgnoreCase);
                Action<string, string, string, string> bind = delegate(string fullTag, string partNr, string variant, string stagePath)
                {
                    if (String.IsNullOrWhiteSpace(fullTag) || String.IsNullOrWhiteSpace(partNr))
                        return;
                    string cleanTag = fullTag.Trim();
                    string cleanPart = partNr.Trim();
                    string cleanVar = String.IsNullOrWhiteSpace(variant) ? "1" : variant.Trim();
                    TagPartBinding existing;
                    if (!table.TryGetValue(cleanTag, out existing))
                    {
                        table[cleanTag] = new TagPartBinding
                        {
                            FullTag = cleanTag,
                            PartNumber = cleanPart,
                            Variant = cleanVar,
                            StagePath = stagePath
                        };
                        return;
                    }
                    if (!String.Equals(existing.PartNumber, cleanPart, StringComparison.OrdinalIgnoreCase))
                    {
                        errors.Add("DUPLICATE_TAG_CONFLICTING_PART: Device tag '" + cleanTag +
                            "' is bound to conflicting part numbers: '" + existing.PartNumber +
                            "' (variant '" + existing.Variant + "', at " + existing.StagePath +
                            ") vs '" + cleanPart + "' (variant '" + cleanVar + "', at " + stagePath + ").");
                    }
                };

                // acInlets
                IList<IDictionary<string, object>> acInlets = GetDictItems(root, "acInlets");
                for (int i = 0; i < acInlets.Count; i++)
                {
                    var item = acInlets[i];
                    var cfg = GetDict(item, "config") ?? item;
                    string plant = GetString(item, "plant") ?? defPlant;
                    string loc = (GetString(item, "location") ?? defLoc).Trim().TrimStart('+');
                    string fieldLoc = (GetString(item, "fieldLocation") ?? defFieldLoc).Trim().TrimStart('+');
                    string p = "acInlets[" + i + "]";
                    bind(QualifyTag(GetString(cfg, "upstreamTag"), plant, fieldLoc), GetString(cfg, "upstreamPart"), GetArticleVariant(cfg, "upstreamArticleVariant"), p + ".upstream");
                    bind(QualifyTag(GetString(cfg, "cableTag"), plant, loc), GetString(cfg, "cablePart"), GetArticleVariant(cfg, "cableArticleVariant"), p + ".cable");
                    bind(QualifyTag(GetString(cfg, "breakerTag"), plant, loc), GetString(cfg, "breakerPart"), GetArticleVariant(cfg, "breakerArticleVariant"), p + ".breaker");
                    var spd = GetDict(cfg, "spd");
                    if (spd != null)
                    {
                        bind(QualifyTag(GetString(spd, "tag"), plant, loc), GetString(spd, "partNumber"), GetArticleVariant(spd), p + ".spd");
                        bind(QualifyTag(GetString(spd, "backupBreakerTag"), plant, loc), GetString(spd, "backupBreakerPart"), GetArticleVariant(spd, "backupBreakerArticleVariant"), p + ".spd.backupBreaker");
                    }
                }

                // acFeeders
                IList<IDictionary<string, object>> acFeeders = GetDictItems(root, "acFeeders");
                for (int i = 0; i < acFeeders.Count; i++)
                {
                    var item = acFeeders[i];
                    string plant = GetString(item, "plant") ?? defPlant;
                    string loc = (GetString(item, "location") ?? defLoc).Trim().TrimStart('+');
                    IList branches = GetList(item, "branches");
                    if (branches == null) continue;
                    for (int b = 0; b < branches.Count; b++)
                    {
                        var br = branches[b] as IDictionary<string, object>;
                        if (br == null) continue;
                        bind(QualifyTag(GetString(br, "breakerTag"), plant, loc), GetString(br, "breakerPart"),
                            GetArticleVariant(br, "breakerArticleVariant"), "acFeeders[" + i + "].branches[" + b + "]");
                    }
                }

                // interCabinetFeeders
                IList<IDictionary<string, object>> icBatches = GetDictItems(root, "interCabinetFeeders");
                for (int i = 0; i < icBatches.Count; i++)
                {
                    var batch = icBatches[i];
                    string batchPlant = GetString(batch, "defaultPlant") ?? GetString(batch, "plant") ?? defPlant;
                    string batchSrcCab = (GetString(batch, "defaultSourceCabinet") ?? GetString(batch, "sourceCabinet") ?? defLoc).Trim().TrimStart('+');
                    IList feeds = GetList(batch, "feeds");
                    if (feeds == null) continue;
                    for (int f = 0; f < feeds.Count; f++)
                    {
                        var fd = feeds[f] as IDictionary<string, object>;
                        if (fd == null) continue;
                        string srcPlant = GetString(fd, "sourcePlant") ?? batchPlant;
                        string srcCab = (GetString(fd, "sourceCabinet") ?? batchSrcCab).Trim().TrimStart('+');
                        string dstPlant = GetString(fd, "targetPlant") ?? srcPlant;
                        string dstCab = (GetString(fd, "targetCabinet") ?? srcCab).Trim().TrimStart('+');
                        string p = "interCabinetFeeders[" + i + "].feeds[" + f + "]";
                        bind(QualifyTag(GetString(fd, "sourceBreakerTag"), srcPlant, srcCab), GetString(fd, "sourceBreakerPart"), GetArticleVariant(fd, "sourceBreakerArticleVariant"), p + ".sourceBreaker");
                        bind(QualifyTag(GetString(fd, "targetBreakerTag"), dstPlant, dstCab), GetString(fd, "targetBreakerPart"), GetArticleVariant(fd, "targetBreakerArticleVariant"), p + ".targetBreaker");
                        bind(QualifyTag(GetString(fd, "cableTag"), srcPlant, srcCab), GetString(fd, "cablePart"), GetArticleVariant(fd, "cableArticleVariant"), p + ".cable");
                    }
                }

                // dcPowerTree
                IDictionary<string, object> dcTree = GetDict(root, "dcPowerTree");
                if (dcTree != null && GetBool(dcTree, "enabled", true))
                {
                    string plant = GetString(dcTree, "plant") ?? defPlant;
                    IList supplies = GetList(dcTree, "supplies");
                    if (supplies != null)
                    {
                        for (int i = 0; i < supplies.Count; i++)
                        {
                            var s = supplies[i] as IDictionary<string, object>;
                            if (s == null) continue;
                            string loc = (GetString(s, "location") ?? defLoc).Trim().TrimStart('+');
                            var comb = GetDict(s, "comb") ?? s;
                            string p = "dcPowerTree.supplies[" + i + "]";
                            bind(QualifyTag(GetString(comb, "acBreakerTag"), plant, loc), GetString(comb, "acBreakerPart"), GetArticleVariant(comb, "acBreakerArticleVariant"), p + ".acBreaker");
                            bind(QualifyTag(GetString(comb, "supplyTag"), plant, loc), GetString(comb, "supplyPart"), GetArticleVariant(comb, "supplyArticleVariant"), p + ".supply");
                            bind(QualifyTag(GetString(comb, "dcBreakerTag"), plant, loc), GetString(comb, "dcBreakerPart"), GetArticleVariant(comb, "dcBreakerArticleVariant"), p + ".dcBreaker");
                        }
                    }
                }

                // cabinetUtilities
                IDictionary<string, object> utilObj = GetDict(root, "cabinetUtilities");
                if (utilObj != null && GetBool(utilObj, "enabled", true))
                {
                    string plant = GetString(utilObj, "plant") ?? defPlant;
                    IList pages = GetList(utilObj, "pages");
                    if (pages != null)
                    {
                        for (int i = 0; i < pages.Count; i++)
                        {
                            var pg = pages[i] as IDictionary<string, object>;
                            if (pg == null) continue;
                            string loc = (GetString(pg, "location") ?? defLoc).Trim().TrimStart('+');
                            var u = GetDict(pg, "utility") ?? pg;
                            string p = "cabinetUtilities.pages[" + i + "]";
                            bind(QualifyTag(GetString(u, "mainBreakerTag"), plant, loc), GetString(u, "mainBreakerPart"), GetArticleVariant(u), p + ".mainBreaker");
                            bind(QualifyTag(GetString(u, "transformerTag"), plant, loc), GetString(u, "transformerPart"), GetArticleVariant(u), p + ".transformer");
                            bind(QualifyTag(GetString(u, "lightBreakerTag"), plant, loc), GetString(u, "lightBreakerPart"), GetArticleVariant(u), p + ".lightBreaker");
                            bind(QualifyTag(GetString(u, "doorSwitchTag"), plant, loc), GetString(u, "doorSwitchPart"), GetArticleVariant(u), p + ".doorSwitch");
                            bind(QualifyTag(GetString(u, "lightTag"), plant, loc), GetString(u, "lightPart"), GetArticleVariant(u), p + ".light");
                            bind(QualifyTag(GetString(u, "socketBreakerTag"), plant, loc), GetString(u, "socketBreakerPart"), GetArticleVariant(u), p + ".socketBreaker");
                            bind(QualifyTag(GetString(u, "socketTag"), plant, loc), GetString(u, "socketPart"), GetArticleVariant(u), p + ".socket");
                            bind(QualifyTag(GetString(u, "fanBreakerTag"), plant, loc), GetString(u, "fanBreakerPart"), GetArticleVariant(u), p + ".fanBreaker");
                            bind(QualifyTag(GetString(u, "fanThermostatTag"), plant, loc), GetString(u, "fanThermostatPart"), GetArticleVariant(u), p + ".fanThermostat");
                            bind(QualifyTag(GetString(u, "fanTag"), plant, loc), GetString(u, "fanPart"), GetArticleVariant(u), p + ".fan");
                            bind(QualifyTag(GetString(u, "heaterBreakerTag"), plant, loc), GetString(u, "heaterBreakerPart"), GetArticleVariant(u), p + ".heaterBreaker");
                            bind(QualifyTag(GetString(u, "heaterThermostatTag"), plant, loc), GetString(u, "heaterThermostatPart"), GetArticleVariant(u), p + ".heaterThermostat");
                            bind(QualifyTag(GetString(u, "heaterTag"), plant, loc), GetString(u, "heaterPart"), GetArticleVariant(u), p + ".heater");
                        }
                    }
                }

                // drives
                IList<IDictionary<string, object>> driveBatches = GetDictItems(root, "drives");
                for (int b = 0; b < driveBatches.Count; b++)
                {
                    var batch = driveBatches[b];
                    string plant = GetString(batch, "plant") ?? defPlant;
                    string loc = (GetString(batch, "location") ?? defLoc).Trim().TrimStart('+');
                    string fieldLoc = (GetString(batch, "fieldLocation") ?? defFieldLoc).Trim().TrimStart('+');
                    IList entries = GetList(batch, "entries");
                    if (entries == null) continue;
                    for (int e = 0; e < entries.Count; e++)
                    {
                        var entry = entries[e] as IDictionary<string, object>;
                        if (entry == null) continue;
                        string p = "drives[" + b + "].entries[" + e + "]";
                        DriveKind kind = ParseEnum(GetString(entry, "kind"), DriveKind.DirectOnLine);
                        if (kind == DriveKind.DirectOnLine)
                        {
                            var dol = GetDict(entry, "directOnLine") ?? entry;
                            bind(QualifyTag(GetString(dol, "breakerTag"), plant, loc), GetString(dol, "breakerPart"), GetArticleVariant(dol), p + ".breaker");
                            bind(QualifyTag(GetString(dol, "contactorTag"), plant, loc), GetString(dol, "contactorPart"), GetArticleVariant(dol), p + ".contactor");
                            bind(QualifyTag(GetString(dol, "motorTag"), plant, fieldLoc), GetString(dol, "motorPart"), GetArticleVariant(dol), p + ".motor");
                            bind(QualifyTag(GetString(dol, "cableTag"), plant, loc), GetString(dol, "cablePart"), GetArticleVariant(dol), p + ".cable");
                        }
                        else if (kind == DriveKind.Reversing)
                        {
                            var rev = GetDict(entry, "reversing") ?? entry;
                            bind(QualifyTag(GetString(rev, "breakerTag"), plant, loc), GetString(rev, "breakerPart"), GetArticleVariant(rev), p + ".breaker");
                            bind(QualifyTag(GetString(rev, "forwardContactorTag"), plant, loc), GetString(rev, "forwardContactorPart"), GetArticleVariant(rev), p + ".forwardContactor");
                            bind(QualifyTag(GetString(rev, "reverseContactorTag"), plant, loc), GetString(rev, "reverseContactorPart"), GetArticleVariant(rev), p + ".reverseContactor");
                            bind(QualifyTag(GetString(rev, "motorTag"), plant, fieldLoc), GetString(rev, "motorPart"), GetArticleVariant(rev), p + ".motor");
                            bind(QualifyTag(GetString(rev, "cableTag"), plant, loc), GetString(rev, "cablePart"), GetArticleVariant(rev), p + ".cable");
                        }
                        else if (kind == DriveKind.StarDelta)
                        {
                            var sd = GetDict(entry, "starDelta") ?? entry;
                            bind(QualifyTag(GetString(sd, "breakerTag"), plant, loc), GetString(sd, "breakerPart"), GetArticleVariant(sd), p + ".breaker");
                            bind(QualifyTag(GetString(sd, "mainContactorTag"), plant, loc), GetString(sd, "mainContactorPart"), GetArticleVariant(sd), p + ".mainContactor");
                            bind(QualifyTag(GetString(sd, "deltaContactorTag"), plant, loc), GetString(sd, "deltaContactorPart"), GetArticleVariant(sd), p + ".deltaContactor");
                            bind(QualifyTag(GetString(sd, "starContactorTag"), plant, loc), GetString(sd, "starContactorPart"), GetArticleVariant(sd), p + ".starContactor");
                            bind(QualifyTag(GetString(sd, "timerTag"), plant, loc), GetString(sd, "timerPart"), GetArticleVariant(sd), p + ".timer");
                            bind(QualifyTag(GetString(sd, "motorTag"), plant, fieldLoc), GetString(sd, "motorPart"), GetArticleVariant(sd), p + ".motor");
                            bind(QualifyTag(GetString(sd, "cableTag"), plant, loc), GetString(sd, "cablePart"), GetArticleVariant(sd), p + ".cable");
                        }
                        else if (kind == DriveKind.Vfd)
                        {
                            var vfd = GetDict(entry, "vfd") ?? entry;
                            bind(QualifyTag(GetString(vfd, "driveTag"), plant, loc), GetString(vfd, "drivePart"), GetArticleVariant(vfd), p + ".drive");
                            bind(QualifyTag(GetString(vfd, "breakerTag"), plant, loc), GetString(vfd, "breakerPart"), GetArticleVariant(vfd), p + ".breaker");
                            bind(QualifyTag(GetString(vfd, "contactorTag"), plant, loc), GetString(vfd, "contactorPart"), GetArticleVariant(vfd), p + ".contactor");
                            bind(QualifyTag(GetString(vfd, "motorTag"), plant, fieldLoc), GetString(vfd, "motorPart"), GetArticleVariant(vfd), p + ".motor");
                            bind(QualifyTag(GetString(vfd, "cableTag"), plant, loc), GetString(vfd, "cablePart"), GetArticleVariant(vfd), p + ".cable");
                            var br = GetDict(vfd, "brakeResistor");
                            if (br != null)
                                bind(QualifyTag(GetString(br, "tag"), plant, loc), GetString(br, "partNumber"), GetArticleVariant(br), p + ".brakeResistor");
                        }
                        else if (kind == DriveKind.Servo)
                        {
                            var srv = GetDict(entry, "servo") ?? entry;
                            bind(QualifyTag(GetString(srv, "driveTag"), plant, loc), GetString(srv, "drivePart"), GetArticleVariant(srv), p + ".drive");
                            bind(QualifyTag(GetString(srv, "breakerTag"), plant, loc), GetString(srv, "breakerPart"), GetArticleVariant(srv), p + ".breaker");
                            bind(QualifyTag(GetString(srv, "controlBreakerTag"), plant, loc), GetString(srv, "controlBreakerPart"), GetArticleVariant(srv), p + ".controlBreaker");
                            bind(QualifyTag(GetString(srv, "motorTag"), plant, fieldLoc), GetString(srv, "motorPart"), GetArticleVariant(srv), p + ".motor");
                            bind(QualifyTag(GetString(srv, "powerCableTag"), plant, loc), GetString(srv, "powerCablePart"), GetArticleVariant(srv), p + ".powerCable");
                            var brake = GetDict(srv, "brake");
                            if (brake != null)
                            {
                                bind(QualifyTag(GetString(brake, "relayTag"), plant, loc), GetString(brake, "relayPart"), GetArticleVariant(brake), p + ".brake.relay");
                                bind(QualifyTag(GetString(brake, "brakeCableTag"), plant, loc), GetString(brake, "brakeCablePart"), GetArticleVariant(brake), p + ".brake.cable");
                            }
                            var enc = GetDict(srv, "encoder");
                            if (enc != null)
                            {
                                bind(QualifyTag(GetString(enc, "encoderTag"), plant, fieldLoc), GetString(enc, "encoderPart"), GetArticleVariant(enc), p + ".encoder");
                                bind(QualifyTag(GetString(enc, "cableTag"), plant, loc), GetString(enc, "cablePart"), GetArticleVariant(enc), p + ".encoder.cable");
                            }
                        }
                    }
                }

                // harnesses
                IDictionary<string, object> harnessObj = GetDict(root, "harnesses");
                if (harnessObj != null && GetBool(harnessObj, "enabled", true))
                {
                    string plant = GetString(harnessObj, "plant") ?? defPlant;
                    IList pages = GetList(harnessObj, "pages");
                    if (pages != null)
                    {
                        for (int i = 0; i < pages.Count; i++)
                        {
                            var pg = pages[i] as IDictionary<string, object>;
                            if (pg == null) continue;
                            string loc = (GetString(pg, "location") ?? defLoc).Trim().TrimStart('+');
                            string fieldLoc = (GetString(pg, "fieldLocation") ?? defFieldLoc).Trim().TrimStart('+');
                            var h = GetDict(pg, "harness") ?? pg;
                            string p = "harnesses.pages[" + i + "]";
                            bind(QualifyTag(GetString(h, "sourceDeviceTag"), plant, loc), GetString(h, "sourceDevicePart"), GetArticleVariant(h), p + ".sourceDevice");
                            bind(QualifyTag(GetString(h, "sourceConnectorTag"), plant, loc), GetString(h, "sourceConnectorPart"), GetArticleVariant(h), p + ".sourceConnector");
                            bind(QualifyTag(GetString(h, "targetDeviceTag"), plant, fieldLoc), GetString(h, "targetDevicePart"), GetArticleVariant(h), p + ".targetDevice");
                            bind(QualifyTag(GetString(h, "targetConnectorTag"), plant, fieldLoc), GetString(h, "targetConnectorPart"), GetArticleVariant(h), p + ".targetConnector");
                            bind(QualifyTag(GetString(h, "cableTag"), plant, loc), GetString(h, "cablePartNumber"), GetArticleVariant(h), p + ".cable");
                        }
                    }
                }

                // plcRacks
                IDictionary<string, object> racksObj = GetDict(root, "plcRacks");
                if (racksObj != null && GetBool(racksObj, "enabled", true))
                {
                    string plant = GetString(racksObj, "plant") ?? defPlant;
                    IList stations = GetList(racksObj, "stations");
                    if (stations != null)
                    {
                        for (int i = 0; i < stations.Count; i++)
                        {
                            var st = stations[i] as IDictionary<string, object>;
                            if (st == null) continue;
                            string loc = (GetString(st, "location") ?? defLoc).Trim().TrimStart('+');
                            IList slots = GetList(st, "slots");
                            if (slots == null) continue;
                            for (int s = 0; s < slots.Count; s++)
                            {
                                var sl = slots[s] as IDictionary<string, object>;
                                if (sl == null) continue;
                                bind(QualifyTag(GetString(sl, "moduleTag"), plant, loc), GetString(sl, "partNumber"),
                                    GetArticleVariant(sl), "plcRacks.stations[" + i + "].slots[" + s + "]");
                            }
                        }
                    }
                }

                // network
                IList<IDictionary<string, object>> netItems = GetDictItems(root, "network");
                for (int i = 0; i < netItems.Count; i++)
                {
                    var item = netItems[i];
                    string plant = GetString(item, "plant") ?? defPlant;
                    string p = "network[" + i + "]";
                    Action<IDictionary<string, object>, string, string, string> bindSwitch = delegate(IDictionary<string, object> sw, string sp, string sl, string spath)
                    {
                        if (sw == null) return;
                        bind(QualifyTag(GetString(sw, "switchTag"), sp, sl), GetString(sw, "switchPartNumber"), GetArticleVariant(sw, "switchArticleVariant"), spath + ".switch");
                        IList links = GetList(sw, "links");
                        if (links == null) return;
                        for (int l = 0; l < links.Count; l++)
                        {
                            var lk = links[l] as IDictionary<string, object>;
                            if (lk == null) continue;
                            bind(QualifyTag(GetString(lk, "peerTag"), sp, sl), GetString(lk, "peerPartNumber"), GetArticleVariant(lk, "peerArticleVariant"), spath + ".links[" + l + "].peer");
                            bind(QualifyTag(GetString(lk, "cableTag"), sp, sl), GetString(lk, "cablePartNumber"), GetArticleVariant(lk, "cableArticleVariant"), spath + ".links[" + l + "].cable");
                        }
                    };
                    if (HasKey(item, "cabinets") || HasKey(item, "trunks"))
                    {
                        IList cabinets = GetList(item, "cabinets");
                        if (cabinets != null)
                        {
                            for (int c = 0; c < cabinets.Count; c++)
                            {
                                var cab = cabinets[c] as IDictionary<string, object>;
                                if (cab == null) continue;
                                string loc = (GetString(cab, "location") ?? defLoc).Trim().TrimStart('+');
                                bindSwitch(GetDict(cab, "switchConfig") ?? cab, plant, loc, p + ".cabinets[" + c + "]");
                            }
                        }
                        IList trunks = GetList(item, "trunks");
                        if (trunks != null)
                        {
                            for (int t = 0; t < trunks.Count; t++)
                            {
                                var tr = trunks[t] as IDictionary<string, object>;
                                if (tr == null) continue;
                                string srcCab = (GetString(tr, "sourceCabinet") ?? defLoc).Trim().TrimStart('+');
                                string dstCab = (GetString(tr, "targetCabinet") ?? defLoc).Trim().TrimStart('+');
                                bind(QualifyTag(GetString(tr, "cableTag"), plant, srcCab), GetString(tr, "cablePartNumber"), GetArticleVariant(tr, "cableArticleVariant"), p + ".trunks[" + t + "].cable");
                                var sc = GetDict(tr, "sourceConverter");
                                if (sc != null)
                                    bind(QualifyTag(GetString(sc, "deviceTag"), plant, srcCab), GetString(sc, "partNumber"), GetArticleVariant(sc), p + ".trunks[" + t + "].sourceConverter");
                                var tc = GetDict(tr, "targetConverter");
                                if (tc != null)
                                    bind(QualifyTag(GetString(tc, "deviceTag"), plant, dstCab), GetString(tc, "partNumber"), GetArticleVariant(tc), p + ".trunks[" + t + "].targetConverter");
                            }
                        }
                    }
                    else if (HasKey(item, "switches"))
                    {
                        IList switches = GetList(item, "switches");
                        if (switches != null)
                        {
                            for (int s = 0; s < switches.Count; s++)
                            {
                                var swItem = switches[s] as IDictionary<string, object>;
                                if (swItem == null) continue;
                                string loc = (GetString(swItem, "location") ?? defLoc).Trim().TrimStart('+');
                                bindSwitch(GetDict(swItem, "switchConfig") ?? swItem, GetString(swItem, "plant") ?? plant, loc, p + ".switches[" + s + "]");
                            }
                        }
                    }
                    else
                    {
                        string loc = (GetString(item, "location") ?? defLoc).Trim().TrimStart('+');
                        bindSwitch(GetDict(item, "switchConfig") ?? item, plant, loc, p);
                    }
                }

                // plcStations
                IList<IDictionary<string, object>> plcStations = GetDictItems(root, "plcStations");
                for (int i = 0; i < plcStations.Count; i++)
                {
                    var st = plcStations[i];
                    string plant = GetString(st, "plant") ?? defPlant;
                    string loc = (GetString(st, "location") ?? defLoc).Trim().TrimStart('+');
                    string fieldLoc = (GetString(st, "fieldLocation") ?? defFieldLoc).Trim().TrimStart('+');
                    string p = "plcStations[" + i + "]";
                    bind(QualifyTag(GetString(st, "plcTag"), plant, loc), GetString(st, "plcPartNumber"), GetArticleVariant(st, "plcArticleVariant"), p + ".plc");
                    IList channels = GetList(st, "channels");
                    if (channels != null)
                    {
                        for (int c = 0; c < channels.Count; c++)
                        {
                            var ch = channels[c] as IDictionary<string, object>;
                            if (ch == null) continue;
                            PlcFieldDeviceKind fk = ParseEnum(GetString(ch, "fieldKind"), PlcFieldDeviceKind.CrossPageOnly);
                            string devLoc = fk == PlcFieldDeviceKind.RelayCoil ? loc : fieldLoc;
                            bind(QualifyTag(GetString(ch, "fieldDeviceTag"), plant, devLoc), GetString(ch, "fieldPartNumber"),
                                GetArticleVariant(ch, "fieldPartVariant"), p + ".channels[" + c + "]");
                        }
                    }
                    IList analog = GetList(st, "analogChannels");
                    if (analog != null)
                    {
                        for (int a = 0; a < analog.Count; a++)
                        {
                            var ach = analog[a] as IDictionary<string, object>;
                            if (ach == null) continue;
                            string afLoc = (GetString(ach, "fieldLocation") ?? fieldLoc).Trim().TrimStart('+');
                            bind(QualifyTag(GetString(ach, "deviceTag"), plant, afLoc), GetString(ach, "partNumber"),
                                GetArticleVariant(ach), p + ".analogChannels[" + a + "]");
                            var cable = GetDict(ach, "cable");
                            if (cable != null)
                                bind(QualifyTag(GetString(cable, "tag"), plant, loc), GetString(cable, "partNumber"),
                                    GetArticleVariant(cable), p + ".analogChannels[" + a + "].cable");
                        }
                    }
                }

                // fieldMechanisms
                IList<IDictionary<string, object>> mechBatches = GetDictItems(root, "fieldMechanisms");
                for (int i = 0; i < mechBatches.Count; i++)
                {
                    var batch = mechBatches[i];
                    string plant = GetString(batch, "plant") ?? defPlant;
                    string loc = (GetString(batch, "location") ?? defLoc).Trim().TrimStart('+');
                    string fieldLoc = (GetString(batch, "fieldLocation") ?? defFieldLoc).Trim().TrimStart('+');
                    IList entries = GetList(batch, "entries");
                    if (entries == null) continue;
                    for (int e = 0; e < entries.Count; e++)
                    {
                        var entry = entries[e] as IDictionary<string, object>;
                        if (entry == null) continue;
                        string p = "fieldMechanisms[" + i + "].entries[" + e + "]";
                        FieldMechanismKind kind = ParseEnum(GetString(entry, "kind"), FieldMechanismKind.DoubleCoilCylinder);
                        if (kind == FieldMechanismKind.DoubleCoilCylinder)
                        {
                            var dcc = GetDict(entry, "doubleCoilCylinder") ?? entry;
                            bind(QualifyTag(GetString(dcc, "valveTag"), plant, fieldLoc), GetString(dcc, "valvePartNumber"), GetArticleVariant(dcc), p + ".valve");
                            bind(QualifyTag(GetString(dcc, "extendSensorTag"), plant, fieldLoc), GetString(dcc, "extendSensorPart"), GetArticleVariant(dcc), p + ".extendSensor");
                            bind(QualifyTag(GetString(dcc, "retractSensorTag"), plant, fieldLoc), GetString(dcc, "retractSensorPart"), GetArticleVariant(dcc), p + ".retractSensor");
                            bind(QualifyTag(GetString(dcc, "cableTag"), plant, loc), GetString(dcc, "cablePartNumber"), GetArticleVariant(dcc), p + ".cable");
                            bind(QualifyTag(GetString(dcc, "sensorCableTag"), plant, loc), GetString(dcc, "sensorCablePart"), GetArticleVariant(dcc), p + ".sensorCable");
                        }
                        else if (kind == FieldMechanismKind.SingleCoilValve)
                        {
                            var scv = GetDict(entry, "singleCoilValve") ?? entry;
                            var valve = GetDict(scv, "valve");
                            if (valve != null)
                            {
                                bind(QualifyTag(GetString(valve, "deviceTag"), plant, fieldLoc), GetString(valve, "partNumber"), GetArticleVariant(valve), p + ".valve");
                                var relay = GetDict(valve, "relay");
                                if (relay != null)
                                    bind(QualifyTag(GetString(relay, "tag"), plant, loc), GetString(relay, "partNumber"), GetArticleVariant(relay), p + ".valve.relay");
                                var cable = GetDict(valve, "cable");
                                if (cable != null)
                                    bind(QualifyTag(GetString(cable, "tag"), plant, loc), GetString(cable, "partNumber"), GetArticleVariant(cable), p + ".valve.cable");
                            }
                            IList fb = GetList(scv, "feedbackSensors");
                            if (fb != null)
                            {
                                for (int f = 0; f < fb.Count; f++)
                                {
                                    var s = fb[f] as IDictionary<string, object>;
                                    if (s == null) continue;
                                    bind(QualifyTag(GetString(s, "deviceTag"), plant, fieldLoc), GetString(s, "partNumber"), GetArticleVariant(s), p + ".feedbackSensors[" + f + "]");
                                    bind(QualifyTag(GetString(s, "cableTag"), plant, loc), GetString(s, "cablePartNumber"), GetArticleVariant(s), p + ".feedbackSensors[" + f + "].cable");
                                }
                            }
                        }
                        else if (kind == FieldMechanismKind.SensorCluster)
                        {
                            var sc = GetDict(entry, "sensorCluster") ?? entry;
                            bind(QualifyTag(GetString(sc, "cableTag"), plant, loc), GetString(sc, "cablePartNumber"), GetArticleVariant(sc), p + ".cable");
                            IList sensors = GetList(sc, "sensors");
                            if (sensors != null)
                            {
                                for (int s = 0; s < sensors.Count; s++)
                                {
                                    var sd = sensors[s] as IDictionary<string, object>;
                                    if (sd == null) continue;
                                    bind(QualifyTag(GetString(sd, "deviceTag"), plant, fieldLoc), GetString(sd, "partNumber"), GetArticleVariant(sd), p + ".sensors[" + s + "]");
                                }
                            }
                        }
                        else if (kind == FieldMechanismKind.HeaterZone)
                        {
                            var hz = GetDict(entry, "heaterZone") ?? entry;
                            bind(QualifyTag(GetString(hz, "breakerTag"), plant, loc), GetString(hz, "breakerPart"), GetArticleVariant(hz), p + ".breaker");
                            bind(QualifyTag(GetString(hz, "ssrTag"), plant, loc), GetString(hz, "ssrPart"), GetArticleVariant(hz), p + ".ssr");
                            bind(QualifyTag(GetString(hz, "heaterTag"), plant, fieldLoc), GetString(hz, "heaterPart"), GetArticleVariant(hz), p + ".heater");
                            bind(QualifyTag(GetString(hz, "tempSensorTag"), plant, fieldLoc), GetString(hz, "tempSensorPart"), GetArticleVariant(hz), p + ".tempSensor");
                            bind(QualifyTag(GetString(hz, "cableTag"), plant, loc), GetString(hz, "cablePartNumber"), GetArticleVariant(hz), p + ".cable");
                            bind(QualifyTag(GetString(hz, "tempCableTag"), plant, loc), GetString(hz, "tempCablePart"), GetArticleVariant(hz), p + ".tempCable");
                        }
                    }
                }

                // fieldLoops
                IList<IDictionary<string, object>> flBatches = GetDictItems(root, "fieldLoops");
                for (int i = 0; i < flBatches.Count; i++)
                {
                    var batch = flBatches[i];
                    string plant = GetString(batch, "plant") ?? defPlant;
                    string loc = (GetString(batch, "location") ?? defLoc).Trim().TrimStart('+');
                    string fieldLoc = (GetString(batch, "fieldLocation") ?? defFieldLoc).Trim().TrimStart('+');
                    IList entries = GetList(batch, "entries");
                    if (entries == null) continue;
                    for (int e = 0; e < entries.Count; e++)
                    {
                        var en = entries[e] as IDictionary<string, object>;
                        if (en == null) continue;
                        string p = "fieldLoops[" + i + "].entries[" + e + "]";
                        FieldLoopKind kind = ParseEnum(GetString(en, "kind"), FieldLoopKind.SingleSolenoidValve);
                        string tagLoc = kind == FieldLoopKind.RelayCoil ? loc : fieldLoc;
                        bind(QualifyTag(GetString(en, "tag"), plant, tagLoc), GetString(en, "partNumber"), GetArticleVariant(en), p);
                        var relay = GetDict(en, "relay");
                        if (relay != null)
                            bind(QualifyTag(GetString(relay, "tag"), plant, loc), GetString(relay, "partNumber"), GetArticleVariant(relay), p + ".relay");
                        var coilBRelay = GetDict(en, "coilBRelay");
                        if (coilBRelay != null)
                            bind(QualifyTag(GetString(coilBRelay, "tag"), plant, loc), GetString(coilBRelay, "partNumber"), GetArticleVariant(coilBRelay), p + ".coilBRelay");
                        bind(QualifyTag(GetString(en, "extendFeedbackTag"), plant, fieldLoc), GetString(en, "extendFeedbackPartNumber"), GetArticleVariant(en), p + ".extendFeedback");
                        bind(QualifyTag(GetString(en, "retractFeedbackTag"), plant, fieldLoc), GetString(en, "retractFeedbackPartNumber"), GetArticleVariant(en), p + ".retractFeedback");
                        bind(QualifyTag(GetString(en, "cableTag"), plant, loc), GetString(en, "cablePartNumber"), GetArticleVariant(en), p + ".cable");
                        var cable = GetDict(en, "cable");
                        if (cable != null)
                            bind(QualifyTag(GetString(cable, "tag"), plant, loc), GetString(cable, "partNumber"), GetArticleVariant(cable), p + ".cable");
                    }
                }

                // safety
                IList<IDictionary<string, object>> safetyItems = GetDictItems(root, "safety");
                for (int i = 0; i < safetyItems.Count; i++)
                {
                    var sf = safetyItems[i];
                    string plant = GetString(sf, "plant") ?? defPlant;
                    string loc = (GetString(sf, "location") ?? defLoc).Trim().TrimStart('+');
                    string fieldLoc = (GetString(sf, "fieldLocation") ?? defFieldLoc).Trim().TrimStart('+');
                    string p = "safety[" + i + "]";
                    bind(QualifyTag(GetString(sf, "controllerTag"), plant, loc), GetString(sf, "controllerPartNumber"), GetArticleVariant(sf, "controllerArticleVariant"), p + ".controller");
                    bind(QualifyTag(GetString(sf, "resetButtonTag"), plant, fieldLoc), GetString(sf, "resetButtonPart"), GetArticleVariant(sf), p + ".resetButton");
                    IList estops = GetList(sf, "emergencyStops");
                    if (estops != null)
                    {
                        for (int j = 0; j < estops.Count; j++)
                        {
                            var es = estops[j] as IDictionary<string, object>;
                            if (es == null) continue;
                            string eLoc = (GetString(es, "location") ?? fieldLoc).Trim().TrimStart('+');
                            bind(QualifyTag(GetString(es, "deviceTag"), plant, eLoc), GetString(es, "partNumber"), GetArticleVariant(es), p + ".emergencyStops[" + j + "]");
                            bind(QualifyTag(GetString(es, "cableTag"), plant, loc), GetString(es, "cablePartNumber"), GetArticleVariant(es), p + ".emergencyStops[" + j + "].cable");
                        }
                    }
                    IList doors = GetList(sf, "safetyDoors");
                    if (doors != null)
                    {
                        for (int j = 0; j < doors.Count; j++)
                        {
                            var dr = doors[j] as IDictionary<string, object>;
                            if (dr == null) continue;
                            string dLoc = (GetString(dr, "location") ?? fieldLoc).Trim().TrimStart('+');
                            bind(QualifyTag(GetString(dr, "deviceTag"), plant, dLoc), GetString(dr, "partNumber"), GetArticleVariant(dr), p + ".safetyDoors[" + j + "]");
                            bind(QualifyTag(GetString(dr, "cableTag"), plant, loc), GetString(dr, "cablePartNumber"), GetArticleVariant(dr), p + ".safetyDoors[" + j + "].cable");
                        }
                    }
                    IList curtains = GetList(sf, "lightCurtains");
                    if (curtains != null)
                    {
                        for (int j = 0; j < curtains.Count; j++)
                        {
                            var lc = curtains[j] as IDictionary<string, object>;
                            if (lc == null) continue;
                            string lcLoc = (GetString(lc, "location") ?? fieldLoc).Trim().TrimStart('+');
                            bind(QualifyTag(GetString(lc, "emitterTag"), plant, lcLoc), GetString(lc, "emitterPartNumber"), GetArticleVariant(lc), p + ".lightCurtains[" + j + "].emitter");
                            bind(QualifyTag(GetString(lc, "receiverTag"), plant, lcLoc), GetString(lc, "receiverPartNumber"), GetArticleVariant(lc), p + ".lightCurtains[" + j + "].receiver");
                            bind(QualifyTag(GetString(lc, "cableTag"), plant, loc), GetString(lc, "cablePartNumber"), GetArticleVariant(lc), p + ".lightCurtains[" + j + "].cable");
                        }
                    }
                    IList zones = GetList(sf, "outputZones");
                    if (zones != null)
                    {
                        for (int z = 0; z < zones.Count; z++)
                        {
                            var zn = zones[z] as IDictionary<string, object>;
                            if (zn == null) continue;
                            bind(QualifyTag(GetString(zn, "contactor1Tag"), plant, loc), GetString(zn, "contactor1Part"), GetArticleVariant(zn), p + ".outputZones[" + z + "].contactor1");
                            bind(QualifyTag(GetString(zn, "contactor2Tag"), plant, loc), GetString(zn, "contactor2Part"), GetArticleVariant(zn), p + ".outputZones[" + z + "].contactor2");
                        }
                    }
                }

                // operatorDoors
                IList<IDictionary<string, object>> opItems = GetDictItems(root, "operatorDoors");
                for (int i = 0; i < opItems.Count; i++)
                {
                    var op = opItems[i];
                    string plant = GetString(op, "plant") ?? defPlant;
                    string cabLoc = (GetString(op, "cabinetLocation") ?? GetString(op, "location") ?? defLoc).Trim().TrimStart('+');
                    string doorLoc = (GetString(op, "doorLocation") ?? cabLoc).Trim().TrimStart('+');
                    string p = "operatorDoors[" + i + "]";
                    bind(QualifyTag(GetString(op, "doorCableTag"), plant, cabLoc), GetString(op, "doorCablePartNumber"), GetArticleVariant(op), p + ".doorCable");
                    IList devs = GetList(op, "devices");
                    if (devs == null) continue;
                    for (int d = 0; d < devs.Count; d++)
                    {
                        var dev = devs[d] as IDictionary<string, object>;
                        if (dev == null) continue;
                        bind(QualifyTag(GetString(dev, "deviceTag"), plant, doorLoc), GetString(dev, "partNumber"), GetArticleVariant(dev), p + ".devices[" + d + "]");
                        bind(QualifyTag(GetString(dev, "supplyBreakerTag"), plant, cabLoc), GetString(dev, "supplyBreakerPart"), GetArticleVariant(dev, "supplyBreakerArticleVariant"), p + ".devices[" + d + "].supplyBreaker");
                    }
                }

                // plcIpOverview
                IList<IDictionary<string, object>> ipItems = GetDictItems(root, "plcIpOverview");
                for (int i = 0; i < ipItems.Count; i++)
                {
                    var ov = ipItems[i];
                    string plant = GetString(ov, "plant") ?? defPlant;
                    string cab = (GetString(ov, "cabinet") ?? GetString(ov, "location") ?? defLoc).Trim().TrimStart('+');
                    bind(QualifyTag(GetString(ov, "plcTag"), plant, cab), GetString(ov, "plcPartNumber"),
                        GetArticleVariant(ov, "plcArticleVariant"), "plcIpOverview[" + i + "].plc");
                }
            }

            private static void ValidateSafetySection(IDictionary<string, object> section, string path, List<string> errors)
            {
                string kindText = GetString(section, "controllerKind");
                SafetyControllerKind kind;
                if (kindText != null && !TryParseEnum<SafetyControllerKind>(kindText, out kind))
                    errors.Add(path + ".controllerKind is invalid: '" + kindText + "'.");
            }

            private static void ValidateOperatorDoorSection(IDictionary<string, object> section, string path, List<string> errors)
            {
                IList devices = GetList(section, "devices");
                if (devices == null) return;
                for (int i = 0; i < devices.Count; i++)
                {
                    var dev = devices[i] as IDictionary<string, object>;
                    if (dev == null) continue;
                    string kindText = GetString(dev, "kind");
                    OperatorDeviceKind kind;
                    if (kindText != null && !TryParseEnum<OperatorDeviceKind>(kindText, out kind))
                        errors.Add(path + ".devices[" + i + "].kind is invalid: '" + kindText + "'.");
                    string shapeText = GetString(dev, "cutoutShape");
                    DoorCutoutShape shape;
                    if (shapeText != null && !TryParseEnum<DoorCutoutShape>(shapeText, out shape))
                        errors.Add(path + ".devices[" + i + "].cutoutShape is invalid: '" + shapeText + "'.");
                }
            }

            // -----------------------------------------------------------------
            // Main End-to-End Orchestration Pipeline (Stages 1..17)
            // -----------------------------------------------------------------

            internal static ProjectBlueprintBuildResult BuildFromJson(
                Project project,
                string jsonText,
                ProjectBlueprintBuildOptions options)
            {
                if (project == null) throw new ArgumentNullException("project");
                if (!project.IsValid) throw new ArgumentException("Supply a valid open EPLAN project.", "project");
                if (project.IsReadOnly) throw new InvalidOperationException("BuildProjectFromBlueprintJson requires a writable EPLAN project.");

                BlueprintValidationResult validation = ValidateJson(jsonText);
                if (!validation.Valid)
                    throw new InvalidDataException("Invalid project blueprint JSON: " + String.Join("; ", validation.Errors));

                IDictionary<string, object> root;
                string parseError;
                if (!TryParseRootObject(jsonText, out root, out parseError))
                    throw new InvalidDataException(parseError);

                var opts = options ?? new ProjectBlueprintBuildOptions();
                IDictionary<string, object> projectObj = GetDict(root, "project");
                var defaults = BuildProjectDefaults(projectObj, opts);

                var beforePages = new HashSet<string>(
                    SafeProjectPages(project).Select(p => p.Name ?? ""),
                    StringComparer.OrdinalIgnoreCase);
                var createdOrder = new List<string>();
                var createdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var executedStages = new List<string>();

                var result = new ProjectBlueprintBuildResult
                {
                    Plant = defaults.Plant,
                    Frame = defaults.Frame
                };

                // Stage 1: hydrate
                IDictionary<string, object> hydrateObj = GetDict(root, "hydrate");
                var needsUserDecisionParts = new List<string>();
                int needsUserDecisionCount = 0;
                int hydrated = ExecuteHydrateStage(project, projectObj, hydrateObj, opts, defaults, executedStages,
                    needsUserDecisionParts, out needsUserDecisionCount);
                result.HydratedArticles = hydrated;
                result.NeedsUserDecisionCount = needsUserDecisionCount;
                result.NeedsUserDecisionParts = needsUserDecisionParts.ToArray();

                // Atomic vendor-macro preflight BEFORE creating any page:
                // refuse missing vendor macros upfront so zero half-built pages are ever created.
                PreflightRequiredVendorMacros(project, root, projectObj, defaults);

                // Stage 2: overview (/1, /2)
                IDictionary<string, object> overviewObj = GetDict(root, "overview");
                if (overviewObj != null && GetBool(overviewObj, "enabled", true))
                {
                    var overviewResult = BuildOverviewAndRoutingPages(project, ParseOverviewConfig(overviewObj, defaults));
                    RecordPage(overviewResult.MechanicalPage, createdOrder, createdSet);
                    RecordPage(overviewResult.RoutingPage, createdOrder, createdSet);
                    executedStages.Add("overview");
                }

                // Optional Stage 2b: routingOverview (/2 declarative system routing overview)
                IList<IDictionary<string, object>> routingOverviewItems = GetDictItems(root, "routingOverview");
                if (routingOverviewItems.Count > 0)
                {
                    for (int i = 0; i < routingOverviewItems.Count; i++)
                    {
                        var rRes = BuildSystemRoutingOverviewPage(project, ParseRoutingOverviewConfig(routingOverviewItems[i], defaults));
                        RecordPage(rRes.Page, createdOrder, createdSet);
                    }
                    executedStages.Add("routingOverview");
                }

                // Stage 3: acInlets (/10+)
                IList<IDictionary<string, object>> acInletItems = GetDictItems(root, "acInlets");
                if (acInletItems.Count > 0)
                {
                    ExecuteAcInletsStage(project, acInletItems, defaults, createdOrder, createdSet);
                    executedStages.Add("acInlets");
                }

                // Stage 4: acFeeders (/11+)
                IList<IDictionary<string, object>> acFeederItems = GetDictItems(root, "acFeeders");
                if (acFeederItems.Count > 0)
                {
                    for (int i = 0; i < acFeederItems.Count; i++)
                    {
                        var feederCfg = ParseAcFeederConfig(acFeederItems[i], defaults);
                        var feederRes = BuildAcFeederPages(project, feederCfg);
                        RecordPages(feederRes.Pages, createdOrder, createdSet);
                    }
                    executedStages.Add("acFeeders");
                }

                // Optional Stage 4b: interCabinetFeeders (paired cross-cabinet outgoing/incoming feeders)
                IList<IDictionary<string, object>> icFeedBatches = GetDictItems(root, "interCabinetFeeders");
                if (icFeedBatches.Count > 0)
                {
                    for (int i = 0; i < icFeedBatches.Count; i++)
                    {
                        var icRes = BuildInterCabinetFeederPairs(project, ParseInterCabinetFeedBatchConfig(icFeedBatches[i], defaults));
                        RecordPages(icRes.SourcePages, createdOrder, createdSet);
                        RecordPages(icRes.TargetPages, createdOrder, createdSet);
                    }
                    executedStages.Add("interCabinetFeeders");
                }

                // Stage 5: dcPowerTree (/20+)
                IDictionary<string, object> dcTreeObj = GetDict(root, "dcPowerTree");
                if (dcTreeObj != null && GetBool(dcTreeObj, "enabled", true))
                {
                    var dcRes = BuildPower24VPages(project, ParsePower24VTreeConfig(dcTreeObj, defaults));
                    RecordPages(dcRes.Pages, createdOrder, createdSet);
                    executedStages.Add("dcPowerTree");
                }

                // Stage 6: cabinetUtilities (/30+)
                IDictionary<string, object> utilObj = GetDict(root, "cabinetUtilities");
                if (utilObj != null && GetBool(utilObj, "enabled", true))
                {
                    var utilRes = BuildCabinetUtilityPages(project, ParseCabinetUtilityBatchConfig(utilObj, defaults));
                    RecordPages(utilRes.Pages, createdOrder, createdSet);
                    executedStages.Add("cabinetUtilities");
                }

                // Stage 7: drives (/50+)
                IList<IDictionary<string, object>> driveBatches = GetDictItems(root, "drives");
                if (driveBatches.Count > 0)
                {
                    ExecuteDrivesStage(project, driveBatches, defaults, createdOrder, createdSet);
                    executedStages.Add("drives");
                }

                // Stage 8: harnesses (/90+ or custom)
                IDictionary<string, object> harnessObj = GetDict(root, "harnesses");
                if (harnessObj != null && GetBool(harnessObj, "enabled", true))
                {
                    var harnessRes = BuildMultiPinHarnessPages(project, ParseHarnessBatchConfig(harnessObj, defaults));
                    RecordPages(harnessRes.Pages, createdOrder, createdSet);
                    executedStages.Add("harnesses");
                }

                // Stage 9: plcRacks (/100+)
                IDictionary<string, object> racksObj = GetDict(root, "plcRacks");
                if (racksObj != null && GetBool(racksObj, "enabled", true))
                {
                    var rackRes = BuildPlcRackHardwarePages(project, ParsePlcRackConfig(racksObj, defaults));
                    RecordPages(rackRes.Pages, createdOrder, createdSet);
                    executedStages.Add("plcRacks");
                }

                // Stages 10 & 11: network (/105+) and plcStations (/150+)
                // When a network link explicitly targets an overviewPage not yet present in the project
                // and plcStations is configured, materialize plcStations first so overview ports resolve.
                IList<IDictionary<string, object>> networkItems = GetDictItems(root, "network");
                IList<IDictionary<string, object>> plcStationItems = GetDictItems(root, "plcStations");
                bool deferNetworkAfterPlc = networkItems.Count > 0 && plcStationItems.Count > 0 &&
                    HasUnresolvedNetworkOverviewReference(project, networkItems);

                if (networkItems.Count > 0 && !deferNetworkAfterPlc)
                {
                    ExecuteNetworkStage(project, networkItems, defaults, createdOrder, createdSet);
                    executedStages.Add("network");
                }

                if (plcStationItems.Count > 0)
                {
                    ExecutePlcStationsStage(project, plcStationItems, defaults, createdOrder, createdSet);
                    executedStages.Add("plcStations");
                }

                if (networkItems.Count > 0 && deferNetworkAfterPlc)
                {
                    ExecuteNetworkStage(project, networkItems, defaults, createdOrder, createdSet);
                    executedStages.Add("network");
                }

                // Stage 12: fieldMechanisms (/200+)
                IList<IDictionary<string, object>> mechBatches = GetDictItems(root, "fieldMechanisms");
                if (mechBatches.Count > 0)
                {
                    for (int i = 0; i < mechBatches.Count; i++)
                    {
                        var mechRes = BuildFieldMechanismPages(project, ParseFieldMechanismBatchConfig(mechBatches[i], defaults));
                        RecordPages(mechRes.Pages, createdOrder, createdSet);
                    }
                    executedStages.Add("fieldMechanisms");
                }

                // Optional Stage 12b: fieldLoops (/200+ declarative field actuator/sensor loops)
                IList<IDictionary<string, object>> fieldLoopBatches = GetDictItems(root, "fieldLoops");
                if (fieldLoopBatches.Count > 0)
                {
                    for (int i = 0; i < fieldLoopBatches.Count; i++)
                    {
                        var flRes = BuildFieldLoopPages(project, ParseFieldLoopBatchConfig(fieldLoopBatches[i], defaults));
                        RecordPages(flRes.Pages, createdOrder, createdSet);
                    }
                    executedStages.Add("fieldLoops");
                }

                // Stage 13: safety (/600+)
                IList<IDictionary<string, object>> safetyItems = GetDictItems(root, "safety");
                if (safetyItems.Count > 0)
                {
                    for (int i = 0; i < safetyItems.Count; i++)
                    {
                        var safetyRes = BuildSafetyPages(project, ParseSafetyConfig(safetyItems[i], defaults));
                        RecordPages(safetyRes.Pages, createdOrder, createdSet);
                    }
                    executedStages.Add("safety");
                }

                // Stage 14: operatorDoors (/700+ and /805)
                IList<IDictionary<string, object>> opDoorItems = GetDictItems(root, "operatorDoors");
                if (opDoorItems.Count > 0)
                {
                    for (int i = 0; i < opDoorItems.Count; i++)
                    {
                        var opRes = BuildOperatorAndDoorPages(project, ParseOperatorDoorConfig(opDoorItems[i], defaults));
                        RecordPages(opRes.SchematicPages, createdOrder, createdSet);
                        RecordPage(opRes.DoorPage, createdOrder, createdSet);
                    }
                    executedStages.Add("operatorDoors");
                }

                // Optional Stage 14b: plcIpOverview (/100 PLC master overview & scanned machine-wide IP table)
                IList<IDictionary<string, object>> plcIpItems = GetDictItems(root, "plcIpOverview");
                if (plcIpItems.Count > 0)
                {
                    for (int i = 0; i < plcIpItems.Count; i++)
                    {
                        var ipRes = BuildPlcOverviewAndIpTablePage(project, ParsePlcIpOverviewConfig(plcIpItems[i], defaults));
                        RecordPages(ipRes.Pages, createdOrder, createdSet);
                    }
                    executedStages.Add("plcIpOverview");
                }

                // Stage 15: panels (/800+)
                var dummyErrors = new List<string>();
                if (IsPanelsEnabled(root, projectObj, dummyErrors))
                {
                    ExecutePanelsStage(project, root, defaults, createdOrder, createdSet);
                    executedStages.Add("panels");
                }

                // Stage 16: finish (AutoBalanceInterruptionStars -> Generate.Connections -> BindCables -> LocationPrefix -> WireNormalize)
                IDictionary<string, object> finishObj = GetDict(root, "finish");
                bool finishRan = false;
                if (finishObj == null || GetBool(finishObj, "enabled", true))
                {
                    var finishOpts = ParseFinishOptions(finishObj, opts, defaults.CoreMap);
                    lastBalanceReport = null;
                    try
                    {
                        FinishProject(project, finishOpts);
                        result.BalanceSummary = lastBalanceReport;
                    }
                    finally
                    {
                        lastBalanceReport = null;
                    }
                    finishRan = true;
                    executedStages.Add("finish");
                }

                // Stage 17: reports (900+)
                IDictionary<string, object> reportsObj = GetDict(root, "reports");
                bool runReports = (reportsObj != null && GetBool(reportsObj, "enabled", true)) || opts.RunStandardReports;
                if (runReports && !opts.DeferReportsToPostCommit)
                {
                    // Ensure native connections exist before reports even if Stage 16 finish was disabled.
                    if (!finishRan)
                        new Generate().Connections(project, true);
                    var reportCfg = ParseStandardReportsConfig(reportsObj, defaults);
                    result.ReportSummary = EnsureStandardReports(project, reportCfg);
                    executedStages.Add("reports");
                }

                // Reconcile any pages created indirectly (e.g., PLC pages or EPLAN standard reports)
                foreach (Page p in SafeProjectPages(project))
                {
                    string name = p.Name ?? "";
                    if (name.Length > 0 && !beforePages.Contains(name))
                        RecordPageName(name, createdOrder, createdSet);
                }

                result.PagesCreated = createdOrder.ToArray();
                result.ExecutedStages = executedStages.ToArray();
                result.CoreCount = CountCableCores(project, defaults.CoreMap, beforePages);
                result.Passed = result.ReportSummary == null || result.ReportSummary.Passed;
                return result;
            }

            internal static StandardReportsResult ExecuteDeferredReportsFromFile(
                Project project,
                string blueprintPath,
                ProjectBlueprintBuildOptions options,
                ProjectBlueprintBuildResult result)
            {
                if (project == null) throw new ArgumentNullException("project");
                if (!project.IsValid) throw new ArgumentException("Supply a valid open EPLAN project.", "project");
                if (project.IsReadOnly) throw new InvalidOperationException("ExecuteDeferredStandardReports requires a writable EPLAN project.");
                if (String.IsNullOrWhiteSpace(blueprintPath))
                    throw new ArgumentException("Blueprint file path is required.", "blueprintPath");

                string fullPath = Path.GetFullPath(blueprintPath.Trim());
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException("Blueprint file was not found: " + fullPath, fullPath);

                string jsonText = File.ReadAllText(fullPath, Encoding.UTF8);
                IDictionary<string, object> root;
                string parseError;
                if (!TryParseRootObject(jsonText, out root, out parseError))
                    throw new InvalidDataException(parseError);

                var effective = new ProjectBlueprintBuildOptions
                {
                    ResolvedPartsPath = options != null ? options.ResolvedPartsPath : null,
                    MacroDirectory = options != null ? options.MacroDirectory : null,
                    BaseDirectory = options != null && !String.IsNullOrWhiteSpace(options.BaseDirectory)
                        ? options.BaseDirectory
                        : Path.GetDirectoryName(fullPath),
                    RunStandardReports = options != null && options.RunStandardReports,
                    ThrowOnUnpairedInterruptions = options != null && options.ThrowOnUnpairedInterruptions,
                    AllowProceduralFallback = options != null && options.AllowProceduralFallback,
                    DeferReportsToPostCommit = false
                };

                IDictionary<string, object> reportsObj = GetDict(root, "reports");
                bool runReports = (reportsObj != null && GetBool(reportsObj, "enabled", true)) || effective.RunStandardReports;
                if (!runReports)
                    return null;

                var beforePages = new HashSet<string>(
                    SafeProjectPages(project).Select(p => p.Name ?? ""),
                    StringComparer.OrdinalIgnoreCase);

                IDictionary<string, object> projectObj = GetDict(root, "project");
                var defaults = BuildProjectDefaults(projectObj, effective);
                var reportCfg = ParseStandardReportsConfig(reportsObj, defaults);
                StandardReportsResult summary = EnsureStandardReports(project, reportCfg);

                if (result != null)
                {
                    result.ReportSummary = summary;

                    var stages = new List<string>(result.ExecutedStages ?? new string[0]);
                    if (!stages.Any(s => String.Equals(s, "reports", StringComparison.OrdinalIgnoreCase)))
                        stages.Add("reports");
                    result.ExecutedStages = stages.ToArray();

                    var pageOrder = new List<string>();
                    var pageSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (result.PagesCreated != null)
                    {
                        for (int i = 0; i < result.PagesCreated.Length; i++)
                            RecordPageName(result.PagesCreated[i], pageOrder, pageSet);
                    }
                    foreach (Page p in SafeProjectPages(project))
                    {
                        string name = p.Name ?? "";
                        if (name.Length > 0 && !beforePages.Contains(name))
                            RecordPageName(name, pageOrder, pageSet);
                    }
                    result.PagesCreated = pageOrder.ToArray();
                    result.Passed = summary == null || summary.Passed;
                }

                return summary;
            }

            // -----------------------------------------------------------------
            // Stage Execution Helpers
            // -----------------------------------------------------------------

            private static ProjectDefaults BuildProjectDefaults(
                IDictionary<string, object> projectObj,
                ProjectBlueprintBuildOptions opts)
            {
                string plant = (GetString(projectObj, "plant") ?? "").Trim().TrimStart('=');
                string location = (GetString(projectObj, "location") ?? "c01").Trim().TrimStart('+');
                string fieldLocation = (GetString(projectObj, "fieldLocation") ?? "f01").Trim().TrimStart('+');
                string frame = GetString(projectObj, "frame") ?? DefaultFrame;

                PointD bl;
                if (!TryGetPoint(projectObj, "bottomLeft", out bl))
                    bl = new PointD(40.0, 56.0);
                PointD tr;
                if (!TryGetPoint(projectObj, "topRight", out tr))
                    tr = new PointD(402.0, 268.0);
                double grid;
                if (!TryGetDouble(projectObj, "gridMm", out grid) || !(grid > 0.0))
                    grid = 4.0;

                string baseDir = !String.IsNullOrWhiteSpace(opts.BaseDirectory)
                    ? Path.GetFullPath(opts.BaseDirectory.Trim())
                    : null;

                string rawMacro = !String.IsNullOrWhiteSpace(opts.MacroDirectory)
                    ? opts.MacroDirectory
                    : GetString(projectObj, "macroDirectory");
                string resolvedMacro = ResolveRelativePath(rawMacro, baseDir);

                string rawResolvedParts = !String.IsNullOrWhiteSpace(opts.ResolvedPartsPath)
                    ? opts.ResolvedPartsPath
                    : GetString(projectObj, "resolvedPartsPath");
                string resolvedParts = ResolveRelativePath(rawResolvedParts, baseDir);
                bool jsonAllowProceduralFallback = GetBool(projectObj, "allowProceduralFallback", false);
                bool effectiveAllowProceduralFallback = (opts != null && opts.AllowProceduralFallback) || jsonAllowProceduralFallback;

                return new ProjectDefaults
                {
                    Plant = plant,
                    Location = location,
                    FieldLocation = fieldLocation,
                    Frame = frame,
                    BottomLeft = bl,
                    TopRight = tr,
                    GridMm = grid,
                    BaseDirectory = baseDir,
                    MacroDirectory = resolvedMacro,
                    ResolvedPartsPath = resolvedParts,
                    AllowProceduralFallback = effectiveAllowProceduralFallback,
                    CoreMap = new EplanApiToolkit.CableCoreMap()
                };
            }

            private static int ExecuteHydrateStage(
                Project project,
                IDictionary<string, object> projectObj,
                IDictionary<string, object> hydrateObj,
                ProjectBlueprintBuildOptions opts,
                ProjectDefaults defaults,
                List<string> executedStages,
                List<string> needsUserDecisionParts,
                out int needsUserDecisionCount)
            {
                needsUserDecisionCount = 0;
                string resolvedPartsPath = !String.IsNullOrWhiteSpace(opts.ResolvedPartsPath)
                    ? ResolveRelativePath(opts.ResolvedPartsPath, defaults.BaseDirectory)
                    : ResolveRelativePath(GetString(hydrateObj, "resolvedPartsPath"), defaults.BaseDirectory) ?? defaults.ResolvedPartsPath;

                string macroDir = !String.IsNullOrWhiteSpace(opts.MacroDirectory)
                    ? ResolveRelativePath(opts.MacroDirectory, defaults.BaseDirectory)
                    : ResolveRelativePath(GetString(hydrateObj, "macroDirectory"), defaults.BaseDirectory) ?? defaults.MacroDirectory;

                var hydrateOpts = new HydrateOptions
                {
                    BaseDirectory = defaults.BaseDirectory,
                    MacroDirectory = macroDir,
                    OverwriteExistingDimensions = GetBool(hydrateObj, "overwriteExistingDimensions", false),
                    BindMacros = GetBool(hydrateObj, "bindMacros", true),
                    ThrowOnNeedsUserDecision = !defaults.AllowProceduralFallback
                };

                var inlineRecords = new List<ResolvedPartRecord>();
                CollectArticleRecords(GetList(projectObj, "articles"), defaults.BaseDirectory, inlineRecords);
                CollectArticleRecords(GetList(hydrateObj, "articles"), defaults.BaseDirectory, inlineRecords);

                if (String.IsNullOrWhiteSpace(resolvedPartsPath) && inlineRecords.Count == 0)
                    return 0;

                int totalHydrated = 0;
                var seenNeedsDecision = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!String.IsNullOrWhiteSpace(resolvedPartsPath))
                {
                    HydrateReport fileReport = HydrateFromResolvedParts(project, resolvedPartsPath, hydrateOpts);
                    totalHydrated += fileReport.HydratedCount;
                    needsUserDecisionCount += fileReport.NeedsUserDecisionCount;
                    if (fileReport.NeedsUserDecisionParts != null)
                    {
                        for (int i = 0; i < fileReport.NeedsUserDecisionParts.Count; i++)
                        {
                            string part = fileReport.NeedsUserDecisionParts[i];
                            if (!String.IsNullOrWhiteSpace(part) && seenNeedsDecision.Add(part))
                                needsUserDecisionParts.Add(part);
                        }
                    }
                }
                if (inlineRecords.Count > 0)
                {
                    HydrateReport inlineReport = HydrateFromRecords(project, inlineRecords, hydrateOpts);
                    totalHydrated += inlineReport.HydratedCount;
                    needsUserDecisionCount += inlineReport.NeedsUserDecisionCount;
                    if (inlineReport.NeedsUserDecisionParts != null)
                    {
                        for (int i = 0; i < inlineReport.NeedsUserDecisionParts.Count; i++)
                        {
                            string part = inlineReport.NeedsUserDecisionParts[i];
                            if (!String.IsNullOrWhiteSpace(part) && seenNeedsDecision.Add(part))
                                needsUserDecisionParts.Add(part);
                        }
                    }
                }

                executedStages.Add("hydrate");
                return totalHydrated;
            }

            private static void CollectArticleRecords(IList items, string baseDir, List<ResolvedPartRecord> target)
            {
                if (items == null) return;
                for (int i = 0; i < items.Count; i++)
                {
                    var row = items[i] as IDictionary<string, object>;
                    if (row == null) continue;
                    string partNumber = GetString(row, "partNumber") ?? GetString(row, "partNr");
                    if (String.IsNullOrWhiteSpace(partNumber)) continue;

                    IDictionary<string, object> dims = GetDict(row, "dimensionsMm") ?? GetDict(row, "dimensions");
                    double w = GetPositiveDouble(row, "widthMm", GetPositiveDouble(row, "width", GetPositiveDouble(dims, "widthMm", GetPositiveDouble(dims, "width", 0.0))));
                    double h = GetPositiveDouble(row, "heightMm", GetPositiveDouble(row, "height", GetPositiveDouble(dims, "heightMm", GetPositiveDouble(dims, "height", 0.0))));
                    double d = GetPositiveDouble(row, "depthMm", GetPositiveDouble(row, "depth", GetPositiveDouble(dims, "depthMm", GetPositiveDouble(dims, "depth", 0.0))));
                    string source = GetString(row, "source") ?? "blueprint";
                    bool requiresDecision = GetBool(row, "requiresUserDecision", false) ||
                        String.Equals(source, "needs_user_decision", StringComparison.OrdinalIgnoreCase);

                    string rawSchematicMacro = GetString(row, "schematicMacroPath");
                    string rawMacro = GetString(row, "macroPath");
                    string rawGroupMacro = GetString(row, "groupSymbolMacroPath") ?? GetString(row, "panelMacroPath");
                    if (String.IsNullOrWhiteSpace(rawGroupMacro) &&
                        !String.IsNullOrWhiteSpace(rawSchematicMacro) &&
                        !String.IsNullOrWhiteSpace(rawMacro) &&
                        !String.Equals(rawSchematicMacro, rawMacro, StringComparison.OrdinalIgnoreCase))
                    {
                        rawGroupMacro = rawMacro;
                    }

                    target.Add(new ResolvedPartRecord
                    {
                        PartNumber = partNumber,
                        Variant = GetString(row, "variant") ?? "1",
                        OrderNumber = GetString(row, "orderNumber") ?? GetString(row, "orderNr"),
                        TypeNumber = GetString(row, "typeNumber") ?? GetString(row, "typeNr") ?? GetString(row, "model"),
                        Description = GetString(row, "description"),
                        Source = source,
                        RequiresUserDecision = requiresDecision,
                        WidthMm = w,
                        HeightMm = h,
                        DepthMm = d,
                        MacroPath = ResolveRelativePath(rawSchematicMacro ?? rawMacro, baseDir),
                        GroupSymbolMacroPath = ResolveRelativePath(rawGroupMacro, baseDir)
                    });
                }
            }

            private sealed class PlannedMacroCheckItem
            {
                public string Tag;
                public string PartNumber;
                public string Variant;
                public bool IsTerminal;
            }

            private static void PreflightRequiredVendorMacros(
                Project project,
                IDictionary<string, object> root,
                IDictionary<string, object> projectObj,
                ProjectDefaults defaults)
            {
                if (defaults.AllowProceduralFallback)
                    return;

                var articleIndex = BuildProjectArticleIndex(project);
                string imageRoot = SafeSubstitutePath("$(MD_IMG)");
                var missing = new List<string>();
                var missingSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                PreflightNetworkSwitches(root, defaults, articleIndex, imageRoot, missing, missingSet);
                PreflightOperatorDoors(root, defaults, articleIndex, imageRoot, missing, missingSet);
                PreflightCabinetPanels(root, projectObj, defaults, articleIndex, imageRoot, missing, missingSet);

                if (missing.Count > 0)
                {
                    throw new InvalidOperationException(
                        "MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED: Blueprint preflight halted before creating any page because " +
                        missing.Count.ToString(CultureInfo.InvariantCulture) +
                        " planned device(s) lack verified vendor .ema macro(s): " +
                        String.Join(", ", missing.ToArray()) +
                        ". Ask the user whether to provide official macros, swap to in-stock models, or explicitly authorize AI procedural drawing (--allow-procedural-fallback / AllowProceduralFallback = true).");
                }
            }

            private static Dictionary<string, Article> BuildProjectArticleIndex(Project project)
            {
                var index = new Dictionary<string, Article>(StringComparer.OrdinalIgnoreCase);
                Article[] articles = EplanProjectCli.SafeProjectArticles(project);
                if (articles == null) return index;
                for (int i = 0; i < articles.Length; i++)
                {
                    Article art = articles[i];
                    if (art == null || !art.IsValid || String.IsNullOrWhiteSpace(art.PartNr))
                        continue;
                    string variant = String.IsNullOrWhiteSpace(art.VariantNr) ? "1" : art.VariantNr.Trim();
                    string key = art.PartNr.Trim() + "|" + variant;
                    if (!index.ContainsKey(key))
                        index[key] = art;
                }
                return index;
            }

            private static void AddMissingVendorMacro(List<string> missing, HashSet<string> missingSet, string entry)
            {
                if (!String.IsNullOrWhiteSpace(entry) && missingSet.Add(entry))
                    missing.Add(entry);
            }

            private static void PreflightNetworkSwitches(
                IDictionary<string, object> root,
                ProjectDefaults defaults,
                Dictionary<string, Article> articleIndex,
                string imageRoot,
                List<string> missing,
                HashSet<string> missingSet)
            {
                IList<IDictionary<string, object>> networkItems = GetDictItems(root, "network");
                for (int i = 0; i < networkItems.Count; i++)
                {
                    IDictionary<string, object> item = networkItems[i];
                    string netPlant = GetString(item, "plant") ?? defaults.Plant;
                    if (HasKey(item, "cabinets") || HasKey(item, "trunks"))
                    {
                        IList cabinets = GetList(item, "cabinets");
                        if (cabinets == null) continue;
                        for (int c = 0; c < cabinets.Count; c++)
                        {
                            var cab = cabinets[c] as IDictionary<string, object>;
                            if (cab == null) continue;
                            string loc = (GetString(cab, "location") ?? defaults.Location).Trim().TrimStart('+');
                            IDictionary<string, object> swDict = GetDict(cab, "switchConfig") ?? cab;
                            CheckOneSwitchVendorMacro(swDict, netPlant, loc, defaults, articleIndex, imageRoot, missing, missingSet);
                        }
                    }
                    else if (HasKey(item, "switches"))
                    {
                        IList switches = GetList(item, "switches");
                        if (switches == null) continue;
                        for (int s = 0; s < switches.Count; s++)
                        {
                            var sw = switches[s] as IDictionary<string, object>;
                            if (sw == null) continue;
                            string loc = (GetString(sw, "location") ?? defaults.Location).Trim().TrimStart('+');
                            IDictionary<string, object> swDict = GetDict(sw, "switchConfig") ?? sw;
                            CheckOneSwitchVendorMacro(swDict, GetString(sw, "plant") ?? netPlant, loc, defaults, articleIndex, imageRoot, missing, missingSet);
                        }
                    }
                    else
                    {
                        string loc = (GetString(item, "location") ?? defaults.Location).Trim().TrimStart('+');
                        IDictionary<string, object> swDict = GetDict(item, "switchConfig") ?? item;
                        CheckOneSwitchVendorMacro(swDict, netPlant, loc, defaults, articleIndex, imageRoot, missing, missingSet);
                    }
                }
            }

            private static void CheckOneSwitchVendorMacro(
                IDictionary<string, object> swDict,
                string plant,
                string loc,
                ProjectDefaults defaults,
                Dictionary<string, Article> articleIndex,
                string imageRoot,
                List<string> missing,
                HashSet<string> missingSet)
            {
                if (swDict == null) return;
                if (defaults.AllowProceduralFallback || GetBool(swDict, "allowProceduralFallback", false))
                    return;
                string switchTag = QualifyTag(GetString(swDict, "switchTag"), plant, loc) ?? GetString(swDict, "switchTag");
                string switchPart = GetString(swDict, "switchPartNumber");
                string switchVar = GetString(swDict, "switchArticleVariant") ?? "1";
                if (String.IsNullOrWhiteSpace(switchTag) && String.IsNullOrWhiteSpace(switchPart))
                    return;
                string fallbackPath = ResolveAssetPath(GetString(swDict, "fallbackMacroPath"), defaults);
                if (!HasHealthyVendorMacro(articleIndex, switchPart, switchVar, 1, false,
                    defaults.MacroDirectory, fallbackPath, defaults, imageRoot))
                {
                    AddMissingVendorMacro(missing, missingSet,
                        "switch " + (switchTag ?? "unknown") + " (" + (switchPart ?? "unknown") + ") [RT=1]");
                }
            }

            private static void PreflightOperatorDoors(
                IDictionary<string, object> root,
                ProjectDefaults defaults,
                Dictionary<string, Article> articleIndex,
                string imageRoot,
                List<string> missing,
                HashSet<string> missingSet)
            {
                IList<IDictionary<string, object>> opItems = GetDictItems(root, "operatorDoors");
                for (int i = 0; i < opItems.Count; i++)
                {
                    IDictionary<string, object> op = opItems[i];
                    if (!GetBool(op, "generateDoorLayout", true)) continue;
                    if (defaults.AllowProceduralFallback || GetBool(op, "allowProceduralFallback", false))
                        continue;

                    string plant = GetString(op, "plant") ?? defaults.Plant;
                    string cabLoc = (GetString(op, "cabinetLocation") ?? GetString(op, "location") ?? defaults.Location).Trim().TrimStart('+');
                    string doorLoc = (GetString(op, "doorLocation") ?? cabLoc).Trim().TrimStart('+');
                    string macroDir = ResolveRelativePath(GetString(op, "macroDirectory"), defaults.BaseDirectory) ?? defaults.MacroDirectory;

                    IList devices = GetList(op, "devices");
                    if (devices == null) continue;
                    for (int d = 0; d < devices.Count; d++)
                    {
                        var dev = devices[d] as IDictionary<string, object>;
                        if (dev == null) continue;
                        string devTag = QualifyTag(GetString(dev, "deviceTag"), plant, doorLoc) ?? GetString(dev, "deviceTag") ?? "unknown";
                        string partNr = GetString(dev, "partNumber");
                        string partVar = GetString(dev, "articleVariant") ?? "1";
                        if (!HasHealthyVendorMacro(articleIndex, partNr, partVar, 6, false,
                            macroDir, null, defaults, imageRoot))
                        {
                            AddMissingVendorMacro(missing, missingSet,
                                "door " + devTag + " (" + (partNr ?? "unparted") + ") [RT=6]");
                        }
                    }
                }
            }

            private static void PreflightCabinetPanels(
                IDictionary<string, object> root,
                IDictionary<string, object> projectObj,
                ProjectDefaults defaults,
                Dictionary<string, Article> articleIndex,
                string imageRoot,
                List<string> missing,
                HashSet<string> missingSet)
            {
                var dummyErrors = new List<string>();
                if (!IsPanelsEnabled(root, projectObj, dummyErrors))
                    return;

                var panelChecks = new List<Tuple<string, string>>();
                object rawPanels = GetRaw(root, "panels");
                var list = rawPanels as IList;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var pd = list[i] as IDictionary<string, object>;
                        if (pd == null || !GetBool(pd, "enabled", true)) continue;
                        if (defaults.AllowProceduralFallback || GetBool(pd, "allowProceduralFallback", false))
                            continue;
                        string macroDir = ResolveRelativePath(GetString(pd, "macroDirectory"), defaults.BaseDirectory) ?? defaults.MacroDirectory;
                        panelChecks.Add(Tuple.Create(macroDir, GetString(pd, "cabinetPrefix")));
                    }
                }
                else
                {
                    var pd = rawPanels as IDictionary<string, object>;
                    bool allow = defaults.AllowProceduralFallback || (pd != null && GetBool(pd, "allowProceduralFallback", false));
                    if (!allow)
                    {
                        string macroDir = pd != null
                            ? (ResolveRelativePath(GetString(pd, "macroDirectory"), defaults.BaseDirectory) ?? defaults.MacroDirectory)
                            : defaults.MacroDirectory;
                        string prefix = pd != null ? GetString(pd, "cabinetPrefix") : null;
                        panelChecks.Add(Tuple.Create(macroDir, prefix));
                    }
                }

                if (panelChecks.Count == 0)
                    return;

                var plannedCabinetItems = CollectPlannedCabinetPanelItems(root, defaults);
                for (int c = 0; c < panelChecks.Count; c++)
                {
                    string macroDir = panelChecks[c].Item1;
                    string prefix = panelChecks[c].Item2;
                    for (int i = 0; i < plannedCabinetItems.Count; i++)
                    {
                        var item = plannedCabinetItems[i];
                        if (!String.IsNullOrWhiteSpace(prefix) &&
                            !String.IsNullOrWhiteSpace(item.Tag) &&
                            !item.Tag.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!HasHealthyVendorMacro(articleIndex, item.PartNumber, item.Variant, 6, item.IsTerminal,
                            macroDir, null, defaults, imageRoot))
                        {
                            AddMissingVendorMacro(missing, missingSet,
                                "panel " + item.Tag + " (" + item.PartNumber + ") [RT=6]");
                        }
                    }
                }
            }

            private static List<PlannedMacroCheckItem> CollectPlannedCabinetPanelItems(
                IDictionary<string, object> root,
                ProjectDefaults defaults)
            {
                var items = new List<PlannedMacroCheckItem>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                Action<string, string, string, bool> addItem = delegate(string tag, string partNr, string variant, bool isTerminal)
                {
                    if (String.IsNullOrWhiteSpace(partNr)) return;
                    string cleanTag = String.IsNullOrWhiteSpace(tag) ? partNr.Trim() : tag.Trim();
                    string cleanPart = partNr.Trim();
                    string cleanVar = String.IsNullOrWhiteSpace(variant) ? "1" : variant.Trim();
                    string key = cleanTag + "|" + cleanPart + "|" + cleanVar + "|" + (isTerminal ? "T" : "D");
                    if (!seen.Add(key)) return;
                    items.Add(new PlannedMacroCheckItem
                    {
                        Tag = cleanTag,
                        PartNumber = cleanPart,
                        Variant = cleanVar,
                        IsTerminal = isTerminal
                    });
                };

                // acInlets
                IList<IDictionary<string, object>> acInlets = GetDictItems(root, "acInlets");
                for (int i = 0; i < acInlets.Count; i++)
                {
                    var item = acInlets[i];
                    var cfg = GetDict(item, "config") ?? item;
                    string plant = GetString(item, "plant") ?? defaults.Plant;
                    string loc = (GetString(item, "location") ?? defaults.Location).Trim().TrimStart('+');
                    addItem(QualifyTag(GetString(cfg, "breakerTag"), plant, loc), GetString(cfg, "breakerPart"),
                        GetArticleVariant(cfg, "breakerArticleVariant"), false);
                    string strip = QualifyTag(GetString(cfg, "stripTag"), plant, loc);
                    addItem(strip, GetString(cfg, "feedTerminalPart"), GetArticleVariant(cfg, "feedTerminalVariant"), true);
                    addItem(strip, GetString(cfg, "neutralTerminalPart"), GetArticleVariant(cfg, "neutralTerminalVariant"), true);
                    addItem(strip, GetString(cfg, "earthTerminalPart"), GetArticleVariant(cfg, "earthTerminalVariant"), true);
                    var spd = GetDict(cfg, "spd");
                    if (spd != null)
                    {
                        addItem(QualifyTag(GetString(spd, "tag"), plant, loc), GetString(spd, "partNumber"), GetArticleVariant(spd), false);
                        addItem(QualifyTag(GetString(spd, "backupBreakerTag"), plant, loc), GetString(spd, "backupBreakerPart"),
                            GetArticleVariant(spd, "backupBreakerArticleVariant"), false);
                    }
                }

                // acFeeders
                IList<IDictionary<string, object>> acFeeders = GetDictItems(root, "acFeeders");
                for (int i = 0; i < acFeeders.Count; i++)
                {
                    var item = acFeeders[i];
                    string plant = GetString(item, "plant") ?? defaults.Plant;
                    string loc = (GetString(item, "location") ?? defaults.Location).Trim().TrimStart('+');
                    IList branches = GetList(item, "branches");
                    if (branches == null) continue;
                    for (int b = 0; b < branches.Count; b++)
                    {
                        var br = branches[b] as IDictionary<string, object>;
                        if (br == null) continue;
                        addItem(QualifyTag(GetString(br, "breakerTag"), plant, loc), GetString(br, "breakerPart"),
                            GetArticleVariant(br, "breakerArticleVariant"), false);
                    }
                }

                // interCabinetFeeders
                IList<IDictionary<string, object>> icBatches = GetDictItems(root, "interCabinetFeeders");
                for (int i = 0; i < icBatches.Count; i++)
                {
                    var batch = icBatches[i];
                    string batchPlant = GetString(batch, "defaultPlant") ?? GetString(batch, "plant") ?? defaults.Plant;
                    string batchSrcCab = (GetString(batch, "defaultSourceCabinet") ?? GetString(batch, "sourceCabinet") ?? defaults.Location).Trim().TrimStart('+');
                    IList feeds = GetList(batch, "feeds");
                    if (feeds == null) continue;
                    for (int f = 0; f < feeds.Count; f++)
                    {
                        var fd = feeds[f] as IDictionary<string, object>;
                        if (fd == null) continue;
                        string srcPlant = GetString(fd, "sourcePlant") ?? batchPlant;
                        string srcCab = (GetString(fd, "sourceCabinet") ?? batchSrcCab).Trim().TrimStart('+');
                        string dstPlant = GetString(fd, "targetPlant") ?? srcPlant;
                        string dstCab = (GetString(fd, "targetCabinet") ?? srcCab).Trim().TrimStart('+');
                        addItem(QualifyTag(GetString(fd, "sourceBreakerTag"), srcPlant, srcCab), GetString(fd, "sourceBreakerPart"),
                            GetArticleVariant(fd, "sourceBreakerArticleVariant"), false);
                        addItem(QualifyTag(GetString(fd, "targetBreakerTag"), dstPlant, dstCab), GetString(fd, "targetBreakerPart"),
                            GetArticleVariant(fd, "targetBreakerArticleVariant"), false);
                        string strip = QualifyTag(GetString(fd, "sourceStripTag"), srcPlant, srcCab);
                        addItem(strip, GetString(fd, "feedTerminalPart"), GetArticleVariant(fd, "feedTerminalVariant"), true);
                        addItem(strip, GetString(fd, "neutralTerminalPart"), GetArticleVariant(fd, "neutralTerminalVariant"), true);
                        addItem(strip, GetString(fd, "earthTerminalPart"), GetArticleVariant(fd, "earthTerminalVariant"), true);
                    }
                }

                // dcPowerTree
                IDictionary<string, object> dcTree = GetDict(root, "dcPowerTree");
                if (dcTree != null && GetBool(dcTree, "enabled", true))
                {
                    string plant = GetString(dcTree, "plant") ?? defaults.Plant;
                    IList supplies = GetList(dcTree, "supplies");
                    if (supplies != null)
                    {
                        for (int i = 0; i < supplies.Count; i++)
                        {
                            var s = supplies[i] as IDictionary<string, object>;
                            if (s == null) continue;
                            string loc = (GetString(s, "location") ?? defaults.Location).Trim().TrimStart('+');
                            var comb = GetDict(s, "comb") ?? s;
                            addItem(QualifyTag(GetString(comb, "acBreakerTag"), plant, loc), GetString(comb, "acBreakerPart"),
                                GetArticleVariant(comb, "acBreakerArticleVariant"), false);
                            addItem(QualifyTag(GetString(comb, "supplyTag"), plant, loc), GetString(comb, "supplyPart"),
                                GetArticleVariant(comb, "supplyArticleVariant"), false);
                            addItem(QualifyTag(GetString(comb, "dcBreakerTag"), plant, loc), GetString(comb, "dcBreakerPart"),
                                GetArticleVariant(comb, "dcBreakerArticleVariant"), false);
                            string strip = QualifyTag(GetString(comb, "stripTag"), plant, loc);
                            addItem(strip, GetString(s, "feedTerminalPart"), GetArticleVariant(s, "feedTerminalVariant"), true);
                            addItem(strip, GetString(s, "neutralTerminalPart"), GetArticleVariant(s, "neutralTerminalVariant"), true);
                            addItem(strip, GetString(s, "earthTerminalPart"), GetArticleVariant(s, "earthTerminalVariant"), true);
                            IList subs = GetList(s, "subDistributions");
                            if (subs != null)
                            {
                                for (int j = 0; j < subs.Count; j++)
                                {
                                    var sub = subs[j] as IDictionary<string, object>;
                                    if (sub == null) continue;
                                    string tLoc = (GetString(sub, "targetLocation") ?? loc).Trim().TrimStart('+');
                                    addItem(QualifyTag(GetString(sub, "subStripTag"), plant, tLoc),
                                        GetString(sub, "feedTerminalPart") ?? GetString(s, "feedTerminalPart"),
                                        GetArticleVariant(sub, "feedTerminalVariant"), true);
                                }
                            }
                        }
                    }
                }

                // cabinetUtilities
                IDictionary<string, object> utilObj = GetDict(root, "cabinetUtilities");
                if (utilObj != null && GetBool(utilObj, "enabled", true))
                {
                    string plant = GetString(utilObj, "plant") ?? defaults.Plant;
                    IList pages = GetList(utilObj, "pages");
                    if (pages != null)
                    {
                        for (int i = 0; i < pages.Count; i++)
                        {
                            var p = pages[i] as IDictionary<string, object>;
                            if (p == null) continue;
                            string loc = (GetString(p, "location") ?? defaults.Location).Trim().TrimStart('+');
                            var u = GetDict(p, "utility") ?? p;
                            string uVar = GetArticleVariant(u);
                            addItem(QualifyTag(GetString(u, "mainBreakerTag"), plant, loc), GetString(u, "mainBreakerPart"), uVar, false);
                            addItem(QualifyTag(GetString(u, "transformerTag"), plant, loc), GetString(u, "transformerPart"), uVar, false);
                            addItem(QualifyTag(GetString(u, "lightBreakerTag"), plant, loc), GetString(u, "lightBreakerPart"), uVar, false);
                            addItem(QualifyTag(GetString(u, "socketBreakerTag"), plant, loc), GetString(u, "socketBreakerPart"), uVar, false);
                            addItem(QualifyTag(GetString(u, "fanBreakerTag"), plant, loc), GetString(u, "fanBreakerPart"), uVar, false);
                            addItem(QualifyTag(GetString(u, "heaterBreakerTag"), plant, loc), GetString(u, "heaterBreakerPart"), uVar, false);
                            string strip = QualifyTag(GetString(u, "stripTag"), plant, loc);
                            addItem(strip, GetString(u, "feedTerminalPart"), uVar, true);
                            addItem(strip, GetString(u, "neutralTerminalPart"), uVar, true);
                            addItem(strip, GetString(u, "earthTerminalPart"), uVar, true);
                        }
                    }
                }

                // drives
                IList<IDictionary<string, object>> driveBatches = GetDictItems(root, "drives");
                for (int b = 0; b < driveBatches.Count; b++)
                {
                    var batch = driveBatches[b];
                    string plant = GetString(batch, "plant") ?? defaults.Plant;
                    string loc = (GetString(batch, "location") ?? defaults.Location).Trim().TrimStart('+');
                    string batchFeed = GetString(batch, "feedTerminalPart");
                    string batchEarth = GetString(batch, "earthTerminalPart");
                    string batchVar = GetArticleVariant(batch);
                    IList entries = GetList(batch, "entries");
                    if (entries == null) continue;
                    for (int e = 0; e < entries.Count; e++)
                    {
                        var entry = entries[e] as IDictionary<string, object>;
                        if (entry == null) continue;
                        DriveKind kind = ParseEnum(GetString(entry, "kind"), DriveKind.DirectOnLine);
                        string entryVar = GetString(entry, "articleVariant") ?? GetString(entry, "variant") ?? batchVar;
                        if (kind == DriveKind.DirectOnLine)
                        {
                            var dol = GetDict(entry, "directOnLine") ?? entry;
                            string dv = GetString(dol, "articleVariant") ?? GetString(dol, "variant") ?? entryVar;
                            addItem(QualifyTag(GetString(dol, "breakerTag"), plant, loc), GetString(dol, "breakerPart"),
                                GetString(dol, "breakerArticleVariant") ?? dv, false);
                            addItem(QualifyTag(GetString(dol, "contactorTag"), plant, loc), GetString(dol, "contactorPart"),
                                GetString(dol, "contactorArticleVariant") ?? dv, false);
                            string strip = QualifyTag(GetString(dol, "stripTag"), plant, loc);
                            addItem(strip, GetString(dol, "feedTerminalPart") ?? GetString(entry, "feedTerminalPart") ?? batchFeed, dv, true);
                            addItem(strip, GetString(dol, "earthTerminalPart") ?? GetString(entry, "earthTerminalPart") ?? batchEarth, dv, true);
                        }
                        else if (kind == DriveKind.Reversing)
                        {
                            var rev = GetDict(entry, "reversing") ?? entry;
                            string rv = GetString(rev, "articleVariant") ?? GetString(rev, "variant") ?? entryVar;
                            addItem(QualifyTag(GetString(rev, "breakerTag"), plant, loc), GetString(rev, "breakerPart"),
                                GetString(rev, "breakerArticleVariant") ?? rv, false);
                            addItem(QualifyTag(GetString(rev, "forwardContactorTag"), plant, loc), GetString(rev, "forwardContactorPart"), rv, false);
                            addItem(QualifyTag(GetString(rev, "reverseContactorTag"), plant, loc), GetString(rev, "reverseContactorPart"), rv, false);
                            string strip = QualifyTag(GetString(rev, "stripTag"), plant, loc);
                            addItem(strip, GetString(rev, "feedTerminalPart") ?? GetString(entry, "feedTerminalPart") ?? batchFeed, rv, true);
                            addItem(strip, GetString(rev, "earthTerminalPart") ?? GetString(entry, "earthTerminalPart") ?? batchEarth, rv, true);
                        }
                        else if (kind == DriveKind.StarDelta)
                        {
                            var sd = GetDict(entry, "starDelta") ?? entry;
                            string sv = GetString(sd, "articleVariant") ?? GetString(sd, "variant") ?? entryVar;
                            addItem(QualifyTag(GetString(sd, "breakerTag"), plant, loc), GetString(sd, "breakerPart"),
                                GetString(sd, "breakerArticleVariant") ?? sv, false);
                            addItem(QualifyTag(GetString(sd, "mainContactorTag"), plant, loc), GetString(sd, "mainContactorPart"), sv, false);
                            addItem(QualifyTag(GetString(sd, "deltaContactorTag"), plant, loc), GetString(sd, "deltaContactorPart"), sv, false);
                            addItem(QualifyTag(GetString(sd, "starContactorTag"), plant, loc), GetString(sd, "starContactorPart"), sv, false);
                            addItem(QualifyTag(GetString(sd, "timerTag"), plant, loc), GetString(sd, "timerPart"), sv, false);
                            string strip = QualifyTag(GetString(sd, "stripTag"), plant, loc);
                            addItem(strip, GetString(sd, "feedTerminalPart") ?? GetString(entry, "feedTerminalPart") ?? batchFeed, sv, true);
                            addItem(strip, GetString(sd, "earthTerminalPart") ?? GetString(entry, "earthTerminalPart") ?? batchEarth, sv, true);
                        }
                        else if (kind == DriveKind.Vfd)
                        {
                            var vfd = GetDict(entry, "vfd") ?? entry;
                            string vv = GetString(vfd, "articleVariant") ?? GetString(vfd, "variant") ?? entryVar;
                            addItem(QualifyTag(GetString(vfd, "driveTag"), plant, loc), GetString(vfd, "drivePart"),
                                GetString(vfd, "driveArticleVariant") ?? vv, false);
                            addItem(QualifyTag(GetString(vfd, "breakerTag"), plant, loc), GetString(vfd, "breakerPart"),
                                GetString(vfd, "breakerArticleVariant") ?? vv, false);
                            addItem(QualifyTag(GetString(vfd, "contactorTag"), plant, loc), GetString(vfd, "contactorPart"), vv, false);
                            var br = GetDict(vfd, "brakeResistor");
                            if (br != null)
                                addItem(QualifyTag(GetString(br, "tag"), plant, loc), GetString(br, "partNumber"), GetArticleVariant(br), false);
                            string strip = QualifyTag(GetString(vfd, "stripTag"), plant, loc);
                            addItem(strip, GetString(vfd, "feedTerminalPart") ?? GetString(entry, "feedTerminalPart") ?? batchFeed, vv, true);
                            addItem(strip, GetString(vfd, "earthTerminalPart") ?? GetString(entry, "earthTerminalPart") ?? batchEarth, vv, true);
                        }
                        else if (kind == DriveKind.Servo)
                        {
                            var srv = GetDict(entry, "servo") ?? entry;
                            string sv = GetString(srv, "articleVariant") ?? GetString(srv, "variant") ?? entryVar;
                            addItem(QualifyTag(GetString(srv, "driveTag"), plant, loc), GetString(srv, "drivePart"),
                                GetString(srv, "driveArticleVariant") ?? sv, false);
                            addItem(QualifyTag(GetString(srv, "breakerTag"), plant, loc), GetString(srv, "breakerPart"),
                                GetString(srv, "breakerArticleVariant") ?? sv, false);
                            addItem(QualifyTag(GetString(srv, "controlBreakerTag"), plant, loc), GetString(srv, "controlBreakerPart"), sv, false);
                            var brake = GetDict(srv, "brake");
                            if (brake != null)
                                addItem(QualifyTag(GetString(brake, "relayTag"), plant, loc), GetString(brake, "relayPart"), GetArticleVariant(brake), false);
                        }
                    }
                }

                // plcRacks
                IDictionary<string, object> racksObj = GetDict(root, "plcRacks");
                if (racksObj != null && GetBool(racksObj, "enabled", true))
                {
                    string plant = GetString(racksObj, "plant") ?? defaults.Plant;
                    IList stations = GetList(racksObj, "stations");
                    if (stations != null)
                    {
                        for (int i = 0; i < stations.Count; i++)
                        {
                            var st = stations[i] as IDictionary<string, object>;
                            if (st == null) continue;
                            string loc = (GetString(st, "location") ?? defaults.Location).Trim().TrimStart('+');
                            IList slots = GetList(st, "slots");
                            if (slots == null) continue;
                            for (int s = 0; s < slots.Count; s++)
                            {
                                var sl = slots[s] as IDictionary<string, object>;
                                if (sl == null || !GetBool(sl, "isMainFunction", false)) continue;
                                addItem(QualifyTag(GetString(sl, "moduleTag"), plant, loc),
                                    GetString(sl, "partNumber"), GetArticleVariant(sl), false);
                            }
                        }
                    }
                }

                // network switches and converters
                IList<IDictionary<string, object>> netItems = GetDictItems(root, "network");
                for (int i = 0; i < netItems.Count; i++)
                {
                    var item = netItems[i];
                    string plant = GetString(item, "plant") ?? defaults.Plant;
                    if (HasKey(item, "cabinets") || HasKey(item, "trunks"))
                    {
                        IList cabinets = GetList(item, "cabinets");
                        if (cabinets != null)
                        {
                            for (int c = 0; c < cabinets.Count; c++)
                            {
                                var cab = cabinets[c] as IDictionary<string, object>;
                                if (cab == null) continue;
                                string loc = (GetString(cab, "location") ?? defaults.Location).Trim().TrimStart('+');
                                var sw = GetDict(cab, "switchConfig") ?? cab;
                                addItem(QualifyTag(GetString(sw, "switchTag"), plant, loc),
                                    GetString(sw, "switchPartNumber"), GetArticleVariant(sw, "switchArticleVariant"), false);
                            }
                        }
                        IList trunks = GetList(item, "trunks");
                        if (trunks != null)
                        {
                            for (int t = 0; t < trunks.Count; t++)
                            {
                                var tr = trunks[t] as IDictionary<string, object>;
                                if (tr == null) continue;
                                var sc = GetDict(tr, "sourceConverter");
                                if (sc != null)
                                    addItem(QualifyTag(GetString(sc, "deviceTag"), plant, (GetString(tr, "sourceCabinet") ?? defaults.Location).Trim().TrimStart('+')),
                                        GetString(sc, "partNumber"), GetArticleVariant(sc), false);
                                var tc = GetDict(tr, "targetConverter");
                                if (tc != null)
                                    addItem(QualifyTag(GetString(tc, "deviceTag"), plant, (GetString(tr, "targetCabinet") ?? defaults.Location).Trim().TrimStart('+')),
                                        GetString(tc, "partNumber"), GetArticleVariant(tc), false);
                            }
                        }
                    }
                    else if (HasKey(item, "switches"))
                    {
                        IList switches = GetList(item, "switches");
                        if (switches != null)
                        {
                            for (int s = 0; s < switches.Count; s++)
                            {
                                var swItem = switches[s] as IDictionary<string, object>;
                                if (swItem == null) continue;
                                string loc = (GetString(swItem, "location") ?? defaults.Location).Trim().TrimStart('+');
                                var sw = GetDict(swItem, "switchConfig") ?? swItem;
                                addItem(QualifyTag(GetString(sw, "switchTag"), GetString(swItem, "plant") ?? plant, loc),
                                    GetString(sw, "switchPartNumber"), GetArticleVariant(sw, "switchArticleVariant"), false);
                            }
                        }
                    }
                    else
                    {
                        string loc = (GetString(item, "location") ?? defaults.Location).Trim().TrimStart('+');
                        var sw = GetDict(item, "switchConfig") ?? item;
                        addItem(QualifyTag(GetString(sw, "switchTag"), plant, loc),
                            GetString(sw, "switchPartNumber"), GetArticleVariant(sw, "switchArticleVariant"), false);
                    }
                }

                // plcStations
                IList<IDictionary<string, object>> plcStations = GetDictItems(root, "plcStations");
                for (int i = 0; i < plcStations.Count; i++)
                {
                    var st = plcStations[i];
                    string plant = GetString(st, "plant") ?? defaults.Plant;
                    string loc = (GetString(st, "location") ?? defaults.Location).Trim().TrimStart('+');
                    addItem(QualifyTag(GetString(st, "plcTag"), plant, loc),
                        GetString(st, "plcPartNumber"), GetArticleVariant(st, "plcArticleVariant"), false);
                    addItem(QualifyTag(GetString(st, "stripTag"), plant, loc), GetString(st, "terminalPartNumber"),
                        GetArticleVariant(st, "terminalArticleVariant"), true);
                    IList channels = GetList(st, "channels");
                    if (channels != null)
                    {
                        for (int c = 0; c < channels.Count; c++)
                        {
                            var ch = channels[c] as IDictionary<string, object>;
                            if (ch == null) continue;
                            if (ParseEnum(GetString(ch, "fieldKind"), PlcFieldDeviceKind.CrossPageOnly) == PlcFieldDeviceKind.RelayCoil)
                            {
                                addItem(QualifyTag(GetString(ch, "fieldDeviceTag"), plant, loc),
                                    GetString(ch, "fieldPartNumber"), GetArticleVariant(ch, "fieldPartVariant"), false);
                            }
                        }
                    }
                }

                // fieldMechanisms (cabinet-side strips, relays, heater breakers/SSRs)
                IList<IDictionary<string, object>> mechBatches = GetDictItems(root, "fieldMechanisms");
                for (int i = 0; i < mechBatches.Count; i++)
                {
                    var batch = mechBatches[i];
                    string plant = GetString(batch, "plant") ?? defaults.Plant;
                    string loc = (GetString(batch, "location") ?? defaults.Location).Trim().TrimStart('+');
                    string stripPrefix = QualifyTag(GetString(batch, "stripTagPrefix"), plant, loc);
                    string bVar = GetArticleVariant(batch);
                    addItem(stripPrefix, GetString(batch, "feedTerminalPart"), bVar, true);
                    addItem(stripPrefix, GetString(batch, "neutralTerminalPart"), bVar, true);
                    addItem(stripPrefix, GetString(batch, "earthTerminalPart"), bVar, true);
                    IList entries = GetList(batch, "entries");
                    if (entries == null) continue;
                    for (int e = 0; e < entries.Count; e++)
                    {
                        var entry = entries[e] as IDictionary<string, object>;
                        if (entry == null) continue;
                        FieldMechanismKind kind = ParseEnum(GetString(entry, "kind"), FieldMechanismKind.DoubleCoilCylinder);
                        if (kind == FieldMechanismKind.SingleCoilValve)
                        {
                            var scv = GetDict(entry, "singleCoilValve") ?? entry;
                            var valve = GetDict(scv, "valve");
                            var relay = valve != null ? GetDict(valve, "relay") : null;
                            if (relay != null)
                                addItem(QualifyTag(GetString(relay, "tag"), plant, loc), GetString(relay, "partNumber"), GetArticleVariant(relay), false);
                        }
                        else if (kind == FieldMechanismKind.HeaterZone)
                        {
                            var hz = GetDict(entry, "heaterZone") ?? entry;
                            string hv = GetArticleVariant(hz);
                            addItem(QualifyTag(GetString(hz, "breakerTag"), plant, loc), GetString(hz, "breakerPart"), hv, false);
                            addItem(QualifyTag(GetString(hz, "ssrTag"), plant, loc), GetString(hz, "ssrPart"), hv, false);
                        }
                    }
                }

                // fieldLoops (cabinet-side relay coils and valve relays)
                IList<IDictionary<string, object>> flBatches = GetDictItems(root, "fieldLoops");
                for (int i = 0; i < flBatches.Count; i++)
                {
                    var batch = flBatches[i];
                    string plant = GetString(batch, "plant") ?? defaults.Plant;
                    string loc = (GetString(batch, "location") ?? defaults.Location).Trim().TrimStart('+');
                    IList entries = GetList(batch, "entries");
                    if (entries == null) continue;
                    for (int e = 0; e < entries.Count; e++)
                    {
                        var entry = entries[e] as IDictionary<string, object>;
                        if (entry == null) continue;
                        FieldLoopKind kind = ParseEnum(GetString(entry, "kind"), FieldLoopKind.SingleSolenoidValve);
                        if (kind == FieldLoopKind.RelayCoil)
                        {
                            addItem(QualifyTag(GetString(entry, "tag"), plant, loc), GetString(entry, "partNumber"), GetArticleVariant(entry), false);
                        }
                        var relay = GetDict(entry, "relay");
                        if (relay != null)
                            addItem(QualifyTag(GetString(relay, "tag"), plant, loc), GetString(relay, "partNumber"), GetArticleVariant(relay), false);
                        var coilBRelay = GetDict(entry, "coilBRelay");
                        if (coilBRelay != null)
                            addItem(QualifyTag(GetString(coilBRelay, "tag"), plant, loc), GetString(coilBRelay, "partNumber"), GetArticleVariant(coilBRelay), false);
                    }
                }

                // safety
                IList<IDictionary<string, object>> safetyItems = GetDictItems(root, "safety");
                for (int i = 0; i < safetyItems.Count; i++)
                {
                    var sf = safetyItems[i];
                    string plant = GetString(sf, "plant") ?? defaults.Plant;
                    string loc = (GetString(sf, "location") ?? defaults.Location).Trim().TrimStart('+');
                    string sfVar = GetArticleVariant(sf);
                    addItem(QualifyTag(GetString(sf, "controllerTag"), plant, loc), GetString(sf, "controllerPartNumber"),
                        GetArticleVariant(sf, "controllerArticleVariant"), false);
                    string stripPrefix = QualifyTag(GetString(sf, "stripTagPrefix"), plant, loc);
                    addItem(stripPrefix, GetString(sf, "feedTerminalPart"), sfVar, true);
                    addItem(stripPrefix, GetString(sf, "earthTerminalPart"), sfVar, true);
                    IList zones = GetList(sf, "outputZones");
                    if (zones != null)
                    {
                        for (int z = 0; z < zones.Count; z++)
                        {
                            var zone = zones[z] as IDictionary<string, object>;
                            if (zone == null) continue;
                            string zv = GetArticleVariant(zone);
                            addItem(QualifyTag(GetString(zone, "contactor1Tag"), plant, loc), GetString(zone, "contactor1Part"), zv, false);
                            addItem(QualifyTag(GetString(zone, "contactor2Tag"), plant, loc), GetString(zone, "contactor2Part"), zv, false);
                        }
                    }
                }

                // operatorDoors (cabinet-side strip and supply breakers)
                IList<IDictionary<string, object>> opItems = GetDictItems(root, "operatorDoors");
                for (int i = 0; i < opItems.Count; i++)
                {
                    var op = opItems[i];
                    string plant = GetString(op, "plant") ?? defaults.Plant;
                    string cabLoc = (GetString(op, "cabinetLocation") ?? GetString(op, "location") ?? defaults.Location).Trim().TrimStart('+');
                    string strip = QualifyTag(GetString(op, "stripTag"), plant, cabLoc);
                    string opVar = GetArticleVariant(op);
                    addItem(strip, GetString(op, "feedTerminalPart"), opVar, true);
                    addItem(strip, GetString(op, "earthTerminalPart"), opVar, true);
                    IList devs = GetList(op, "devices");
                    if (devs == null) continue;
                    for (int d = 0; d < devs.Count; d++)
                    {
                        var dev = devs[d] as IDictionary<string, object>;
                        if (dev == null) continue;
                        addItem(QualifyTag(GetString(dev, "supplyBreakerTag"), plant, cabLoc),
                            GetString(dev, "supplyBreakerPart"), GetArticleVariant(dev, "supplyBreakerArticleVariant"), false);
                    }
                }

                // plcIpOverview (main PLC master)
                IList<IDictionary<string, object>> ipItems = GetDictItems(root, "plcIpOverview");
                for (int i = 0; i < ipItems.Count; i++)
                {
                    var ov = ipItems[i];
                    if (!GetBool(ov, "plcIsMainFunction", true)) continue;
                    string plant = GetString(ov, "plant") ?? defaults.Plant;
                    string cab = (GetString(ov, "cabinet") ?? GetString(ov, "location") ?? defaults.Location).Trim().TrimStart('+');
                    addItem(QualifyTag(GetString(ov, "plcTag"), plant, cab),
                        GetString(ov, "plcPartNumber"), GetArticleVariant(ov, "plcArticleVariant"), false);
                }

                return items;
            }

            private static bool HasHealthyVendorMacro(
                Dictionary<string, Article> articleIndex,
                string partNr,
                string partVar,
                int requiredFuncType,
                bool isTerminal,
                string macroDirectory,
                string explicitMacroPath,
                ProjectDefaults defaults,
                string imageRoot)
            {
                return !String.IsNullOrWhiteSpace(ResolveHealthyVendorMacroPath(
                    articleIndex, partNr, partVar, requiredFuncType, isTerminal,
                    macroDirectory, explicitMacroPath, defaults, imageRoot));
            }

            private static string ResolveHealthyVendorMacroPath(
                Dictionary<string, Article> articleIndex,
                string partNr,
                string partVar,
                int requiredFuncType,
                bool isTerminal,
                string macroDirectory,
                string explicitMacroPath,
                ProjectDefaults defaults,
                string imageRoot)
            {
                if (!String.IsNullOrWhiteSpace(explicitMacroPath))
                {
                    string resolvedExplicit = ResolveMacroCandidatePath(explicitMacroPath, defaults);
                    if (IsHealthyVendorMacroFile(resolvedExplicit, requiredFuncType, imageRoot))
                        return resolvedExplicit;
                }

                Article article = null;
                string normPart = String.IsNullOrWhiteSpace(partNr) ? null : partNr.Trim();
                string normVar = String.IsNullOrWhiteSpace(partVar) ? "1" : partVar.Trim();
                if (normPart != null)
                    articleIndex.TryGetValue(normPart + "|" + normVar, out article);

                if (article != null)
                {
                    string groupMacro = SafeArticlePropString(article.Properties.ARTICLE_GROUPSYMBOLMACRO);
                    string primaryMacro = SafeArticlePropString(article.Properties.ARTICLE_MACRO);
                    string[] ordered = isTerminal
                        ? new[] { groupMacro, primaryMacro }
                        : new[] { primaryMacro, groupMacro };
                    for (int i = 0; i < ordered.Length; i++)
                    {
                        if (String.IsNullOrWhiteSpace(ordered[i])) continue;
                        string resolved = ResolveMacroCandidatePath(ordered[i], defaults);
                        if (IsHealthyVendorMacroFile(resolved, requiredFuncType, imageRoot))
                            return resolved;
                    }
                }

                if (!String.IsNullOrWhiteSpace(macroDirectory) && Directory.Exists(macroDirectory) && normPart != null)
                {
                    string dirFull = Path.GetFullPath(macroDirectory);
                    string varSuffix = String.Equals(normVar, "1", StringComparison.OrdinalIgnoreCase) ? "" : "-" + normVar;
                    var baseNames = new List<string>();
                    string safePart = SafeMacroFileName(normPart);
                    string safeOrder = article != null ? SafeMacroFileName(SafeArticlePropString(article.Properties.ARTICLE_ORDERNR)) : null;
                    string strippedPart = SafeMacroFileName(StripBrandPrefixForMatch(normPart));
                    if (safePart != null) baseNames.Add(safePart);
                    if (safeOrder != null && !baseNames.Contains(safeOrder, StringComparer.OrdinalIgnoreCase))
                        baseNames.Add(safeOrder);
                    if (strippedPart != null && !baseNames.Contains(strippedPart, StringComparer.OrdinalIgnoreCase))
                        baseNames.Add(strippedPart);

                    var dirCandidates = new List<string>();
                    if (isTerminal)
                    {
                        for (int b = 0; b < baseNames.Count; b++)
                        {
                            if (varSuffix.Length > 0)
                                dirCandidates.Add(Path.Combine(dirFull, "single-" + baseNames[b] + varSuffix + ".ema"));
                            dirCandidates.Add(Path.Combine(dirFull, "single-" + baseNames[b] + ".ema"));
                        }
                    }
                    for (int b = 0; b < baseNames.Count; b++)
                    {
                        if (varSuffix.Length > 0)
                            dirCandidates.Add(Path.Combine(dirFull, baseNames[b] + varSuffix + ".ema"));
                        dirCandidates.Add(Path.Combine(dirFull, baseNames[b] + ".ema"));
                    }
                    for (int i = 0; i < dirCandidates.Count; i++)
                    {
                        if (IsHealthyVendorMacroFile(dirCandidates[i], requiredFuncType, imageRoot))
                            return dirCandidates[i];
                    }
                }

                return null;
            }

            private static string SafeArticlePropString(PropertyValue value)
            {
                if (value == null) return "";
                try { return value.IsEmpty ? "" : (value.ToString() ?? "").Trim(); }
                catch (BaseException) { return ""; }
                catch (InvalidCastException) { return ""; }
            }

            private static string SafeSubstitutePath(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return null;
                try
                {
                    string substituted = PathMap.SubstitutePath(raw.Trim());
                    if (String.IsNullOrWhiteSpace(substituted) || substituted.StartsWith("$(", StringComparison.Ordinal))
                        return null;
                    return substituted.Trim();
                }
                catch (BaseException) { return null; }
                catch (ArgumentException) { return null; }
            }

            private static string SafeMacroFileName(string name)
            {
                if (String.IsNullOrWhiteSpace(name)) return null;
                string trimmed = name.Trim();
                if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    !String.Equals(trimmed, Path.GetFileName(trimmed), StringComparison.Ordinal))
                    return null;
                return trimmed;
            }

            private static string ResolveMacroCandidatePath(string rawPath, ProjectDefaults defaults)
            {
                if (String.IsNullOrWhiteSpace(rawPath)) return null;
                string trimmed = rawPath.Trim().Trim('"');
                if (trimmed.Length == 0 || trimmed.IndexOf("://", StringComparison.Ordinal) >= 0)
                    return null;
                try
                {
                    string expanded = PathMap.SubstitutePath(trimmed);
                    if (String.IsNullOrWhiteSpace(expanded)) return null;
                    expanded = expanded.Trim();
                    if (expanded.StartsWith("$(", StringComparison.Ordinal))
                        return null;
                    if (!Path.IsPathRooted(expanded))
                    {
                        string mdMacros = SafeSubstitutePath("$(MD_MACROS)");
                        if (!String.IsNullOrWhiteSpace(mdMacros))
                        {
                            string underMd = Path.GetFullPath(Path.Combine(mdMacros, expanded));
                            if (File.Exists(underMd)) return underMd;
                        }
                        if (!String.IsNullOrWhiteSpace(defaults.MacroDirectory))
                        {
                            string underDir = Path.GetFullPath(Path.Combine(defaults.MacroDirectory, expanded));
                            if (File.Exists(underDir)) return underDir;
                        }
                        if (!String.IsNullOrWhiteSpace(defaults.BaseDirectory))
                        {
                            string underBase = Path.GetFullPath(Path.Combine(defaults.BaseDirectory, expanded));
                            if (File.Exists(underBase)) return underBase;
                        }
                        return Path.GetFullPath(expanded);
                    }
                    return Path.GetFullPath(expanded);
                }
                catch (BaseException) { return null; }
                catch (ArgumentException) { return null; }
                catch (IOException) { return null; }
                catch (NotSupportedException) { return null; }
            }

            private static bool IsHealthyVendorMacroFile(string fullPath, int requiredFuncType, string imageRoot)
            {
                if (String.IsNullOrWhiteSpace(fullPath)) return false;
                if (!String.Equals(Path.GetExtension(fullPath), ".ema", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (!File.Exists(fullPath)) return false;
                try
                {
                    var settings = new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null
                    };
                    var doc = new XmlDocument();
                    doc.XmlResolver = null;
                    using (var reader = XmlReader.Create(fullPath, settings))
                        doc.Load(reader);
                    if (doc.DocumentElement == null) return false;
                    string targetRt = requiredFuncType.ToString(CultureInfo.InvariantCulture);
                    string macroDir = Path.GetDirectoryName(fullPath);
                    foreach (XmlNode node in doc.DocumentElement.ChildNodes)
                    {
                        var elem = node as XmlElement;
                        if (elem == null || !String.Equals(elem.LocalName, "MacroVariant", StringComparison.Ordinal))
                            continue;
                        if (!String.Equals(elem.GetAttribute("MacroFuncType"), targetRt, StringComparison.Ordinal))
                            continue;
                        bool hasContent = false;
                        bool brokenImage = false;
                        WalkMacroVariantNodes(elem, macroDir, imageRoot, requiredFuncType == 6, ref hasContent, ref brokenImage);
                        if (hasContent && !brokenImage)
                            return true;
                    }
                    return false;
                }
                catch (XmlException) { return false; }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
                catch (ArgumentException) { return false; }
            }

            private static void WalkMacroVariantNodes(
                XmlElement parent,
                string macroDir,
                string imageRoot,
                bool checkImages,
                ref bool hasContent,
                ref bool brokenImage)
            {
                foreach (XmlNode child in parent.ChildNodes)
                {
                    var elem = child as XmlElement;
                    if (elem == null) continue;
                    string name = elem.LocalName;
                    if (name.Length >= 2 && name[0] == 'O' && !String.Equals(name, "O4", StringComparison.Ordinal))
                    {
                        bool allDigits = true;
                        for (int i = 1; i < name.Length; i++)
                        {
                            if (!Char.IsDigit(name[i])) { allDigits = false; break; }
                        }
                        if (allDigits) hasContent = true;
                    }
                    if (checkImages && String.Equals(name, "O91", StringComparison.Ordinal))
                    {
                        string imgRef = elem.GetAttribute("A1671");
                        if (!String.IsNullOrWhiteSpace(imgRef) && !MacroImageFileExists(imgRef, macroDir, imageRoot))
                            brokenImage = true;
                    }
                    if (elem.HasChildNodes)
                        WalkMacroVariantNodes(elem, macroDir, imageRoot, checkImages, ref hasContent, ref brokenImage);
                }
            }

            private static bool MacroImageFileExists(string rawRef, string macroDir, string imageRoot)
            {
                string trimmed = rawRef.Trim().Trim('"');
                if (trimmed.Length == 0) return true;
                try
                {
                    string expanded = PathMap.SubstitutePath(trimmed);
                    if (!String.IsNullOrWhiteSpace(expanded) && !expanded.StartsWith("$(", StringComparison.Ordinal))
                    {
                        if (Path.IsPathRooted(expanded))
                            return File.Exists(expanded) && new FileInfo(expanded).Length > 0;
                        if (!String.IsNullOrWhiteSpace(macroDir))
                        {
                            string relMacro = Path.Combine(macroDir, expanded);
                            if (File.Exists(relMacro) && new FileInfo(relMacro).Length > 0) return true;
                        }
                        if (!String.IsNullOrWhiteSpace(imageRoot))
                        {
                            string relImg = Path.Combine(imageRoot, expanded);
                            if (File.Exists(relImg) && new FileInfo(relImg).Length > 0) return true;
                        }
                    }
                }
                catch (BaseException) { return false; }
                catch (ArgumentException) { return false; }
                catch (IOException) { return false; }
                catch (NotSupportedException) { return false; }
                return false;
            }

            private static void ExecuteAcInletsStage(
                Project project,
                IList<IDictionary<string, object>> items,
                ProjectDefaults defaults,
                List<string> createdOrder,
                HashSet<string> createdSet)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    IDictionary<string, object> item = items[i];
                    IDictionary<string, object> cfgDict = GetDict(item, "config") ?? item;
                    string plant = GetString(item, "plant") ?? defaults.Plant;
                    string loc = (GetString(item, "location") ?? defaults.Location).Trim().TrimStart('+');
                    string fieldLoc = (GetString(item, "fieldLocation") ?? defaults.FieldLocation).Trim().TrimStart('+');
                    string frame = GetString(item, "frame") ?? defaults.Frame;
                    string counter = GetString(item, "pageCounter") ??
                        GetInt(item, "pageNumber", 10 + i).ToString(CultureInfo.InvariantCulture);
                    string title = GetString(item, "title") ?? "三相五线进线与总开关";

                    var page = CreatePage(project, plant, loc, counter, title, frame: frame);
                    RecordPage(page, createdOrder, createdSet);

                    var cfg = ParseMainAcInletConfig(cfgDict, plant, loc, fieldLoc, defaults);
                    AddMainAcInlet(page, cfg);
                }
            }

            private static void ExecuteDrivesStage(
                Project project,
                IList<IDictionary<string, object>> batches,
                ProjectDefaults defaults,
                List<string> createdOrder,
                HashSet<string> createdSet)
            {
                for (int b = 0; b < batches.Count; b++)
                {
                    IDictionary<string, object> batchDict = batches[b];
                    string batchFeedPart = GetString(batchDict, "feedTerminalPart");
                    string batchEarthPart = GetString(batchDict, "earthTerminalPart");
                    string batchStripDesc = GetString(batchDict, "stripDescription");

                    var entryTerminalMeta = new List<Tuple<string, string, string>>();
                    var config = ParseDriveBatchConfig(batchDict, defaults, batchFeedPart, batchEarthPart, batchStripDesc, entryTerminalMeta);
                    var driveRes = BuildDrivePages(project, config);
                    RecordPages(driveRes.Pages, createdOrder, createdSet);

                    // DirectOnLine, Reversing, and StarDelta leave terminal strip finalization to caller.
                    int blockIdx = 0;
                    for (int p = 0; p < driveRes.Plan.Count && p < driveRes.Pages.Count; p++)
                    {
                        var planned = driveRes.Plan[p];
                        var page = driveRes.Pages[p];
                        if (planned.Slots == null) continue;
                        for (int s = 0; s < planned.Slots.Length; s++)
                        {
                            if (blockIdx >= driveRes.Blocks.Count) break;
                            var slot = planned.Slots[s];
                            var block = driveRes.Blocks[blockIdx++];
                            string stripTag = null;
                            if (slot.Entry.Kind == DriveKind.DirectOnLine && slot.Entry.DirectOnLine != null)
                                stripTag = slot.Entry.DirectOnLine.StripTag;
                            else if (slot.Entry.Kind == DriveKind.Reversing && slot.Entry.Reversing != null)
                                stripTag = slot.Entry.Reversing.StripTag;
                            else if (slot.Entry.Kind == DriveKind.StarDelta && slot.Entry.StarDelta != null)
                                stripTag = slot.Entry.StarDelta.StripTag;

                            if (!String.IsNullOrWhiteSpace(stripTag) &&
                                block != null && block.Terminals.Count > 0 &&
                                slot.EntryIndex >= 0 && slot.EntryIndex < entryTerminalMeta.Count)
                            {
                                var meta = entryTerminalMeta[slot.EntryIndex];
                                if (!String.IsNullOrWhiteSpace(meta.Item1) || !String.IsNullOrWhiteSpace(meta.Item2) || !String.IsNullOrWhiteSpace(meta.Item3))
                                {
                                    FinalizeTerminalStrip(page, stripTag, block.Terminals,
                                        meta.Item1, null, meta.Item2, meta.Item3);
                                }
                            }
                        }
                    }
                }
            }

            private static bool HasUnresolvedNetworkOverviewReference(
                Project project,
                IList<IDictionary<string, object>> networkItems)
            {
                for (int i = 0; i < networkItems.Count; i++)
                {
                    IDictionary<string, object> item = networkItems[i];
                    if (HasUnresolvedLinks(project, GetList(item, "links")))
                        return true;
                    IList cabinets = GetList(item, "cabinets");
                    if (cabinets != null)
                    {
                        for (int c = 0; c < cabinets.Count; c++)
                        {
                            var cab = cabinets[c] as IDictionary<string, object>;
                            if (cab == null) continue;
                            var swCfg = GetDict(cab, "switchConfig") ?? cab;
                            if (HasUnresolvedLinks(project, GetList(swCfg, "links")))
                                return true;
                        }
                    }
                    IList switches = GetList(item, "switches");
                    if (switches != null)
                    {
                        for (int s = 0; s < switches.Count; s++)
                        {
                            var sw = switches[s] as IDictionary<string, object>;
                            if (sw == null) continue;
                            var swCfg = GetDict(sw, "switchConfig") ?? sw;
                            if (HasUnresolvedLinks(project, GetList(swCfg, "links")))
                                return true;
                        }
                    }
                }
                return false;
            }

            private static bool HasUnresolvedLinks(Project project, IList links)
            {
                if (links == null) return false;
                for (int i = 0; i < links.Count; i++)
                {
                    var link = links[i] as IDictionary<string, object>;
                    if (link == null) continue;
                    string ovRef = GetString(link, "overviewPage");
                    if (!String.IsNullOrWhiteSpace(ovRef) && FindProjectPage(project, ovRef) == null)
                        return true;
                }
                return false;
            }

            private static void ExecuteNetworkStage(
                Project project,
                IList<IDictionary<string, object>> items,
                ProjectDefaults defaults,
                List<string> createdOrder,
                HashSet<string> createdSet)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    IDictionary<string, object> item = items[i];
                    if (HasKey(item, "cabinets") || HasKey(item, "trunks"))
                    {
                        var multiCfg = ParseMultiCabinetNetworkConfig(project, item, defaults);
                        var netRes = BuildMultiCabinetNetworkPages(project, multiCfg);
                        RecordPages(netRes.Pages, createdOrder, createdSet);
                    }
                    else if (HasKey(item, "switches"))
                    {
                        IList switches = GetList(item, "switches");
                        if (switches == null) continue;
                        int startPage = GetInt(item, "startPageNumber", 105);
                        for (int s = 0; s < switches.Count; s++)
                        {
                            var sw = switches[s] as IDictionary<string, object>;
                            if (sw == null) continue;
                            BuildSingleSwitchPage(project, sw, startPage + s, defaults, createdOrder, createdSet);
                        }
                    }
                    else
                    {
                        BuildSingleSwitchPage(project, item, 105 + i, defaults, createdOrder, createdSet);
                    }
                }
            }

            private static void BuildSingleSwitchPage(
                Project project,
                IDictionary<string, object> item,
                int defaultPageNumber,
                ProjectDefaults defaults,
                List<string> createdOrder,
                HashSet<string> createdSet)
            {
                string plant = GetString(item, "plant") ?? defaults.Plant;
                string loc = (GetString(item, "location") ?? defaults.Location).Trim().TrimStart('+');
                string frame = GetString(item, "frame") ?? defaults.Frame;
                string counter = GetString(item, "pageCounter") ??
                    GetInt(item, "pageNumber", defaultPageNumber).ToString(CultureInfo.InvariantCulture);
                string title = GetString(item, "title") ?? "控制网络与现场站接口";

                var page = CreatePage(project, plant, loc, counter, title, frame: frame);
                RecordPage(page, createdOrder, createdSet);

                IDictionary<string, object> swDict = GetDict(item, "switchConfig") ?? item;
                var swCfg = ParseSwitchTopologyConfig(project, swDict, plant, loc, defaults);
                AddEthernetSwitchTopology(page, swCfg);
            }

            private static void ExecutePlcStationsStage(
                Project project,
                IList<IDictionary<string, object>> stations,
                ProjectDefaults defaults,
                List<string> createdOrder,
                HashSet<string> createdSet)
            {
                for (int i = 0; i < stations.Count; i++)
                {
                    IDictionary<string, object> stationDict = stations[i];
                    var stationCfg = ParsePlcStationConfig(stationDict, defaults, 150 + i * 10);
                    if ((stationCfg.PowerPins != null && stationCfg.PowerPins.Length > 0) ||
                        (stationCfg.Channels != null && stationCfg.Channels.Length > 0))
                    {
                        IList<CircuitBlockResult> plcBlocks = BuildPlcPages(project, stationCfg);
                        RecordBlockPages(plcBlocks, createdOrder, createdSet);
                    }

                    IList analogList = GetList(stationDict, "analogChannels");
                    if (analogList != null && analogList.Count > 0)
                    {
                        var validAnalog = new List<IDictionary<string, object>>();
                        for (int a = 0; a < analogList.Count; a++)
                        {
                            var chDict = analogList[a] as IDictionary<string, object>;
                            if (chDict != null) validAnalog.Add(chDict);
                        }
                        if (validAnalog.Count > 0)
                        {
                            string baseAnalogCounter = GetString(stationDict, "analogPageCounter") ??
                                GetInt(stationDict, "analogPageNumber", stationCfg.StartPageNumber + 5).ToString(CultureInfo.InvariantCulture);
                            string baseAnalogTitle = GetString(stationDict, "analogPageTitle") ?? (stationCfg.PageTitlePrefix + " 模拟量回路");
                            int maxAnalogPerPage = Math.Max(1, Math.Min(4, GetInt(stationDict, "maxAnalogChannelsPerPage", 4)));
                            var analogPages = new Dictionary<int, Page>();

                            for (int a = 0; a < validAnalog.Count; a++)
                            {
                                int pageIdx = a / maxAnalogPerPage;
                                int slotIdx = a % maxAnalogPerPage;
                                Page analogPage;
                                if (!analogPages.TryGetValue(pageIdx, out analogPage))
                                {
                                    string pageCounter = pageIdx == 0
                                        ? baseAnalogCounter
                                        : baseAnalogCounter + "." + pageIdx.ToString(CultureInfo.InvariantCulture);
                                    string pageTitle = pageIdx == 0
                                        ? baseAnalogTitle
                                        : baseAnalogTitle + " (续 " + pageIdx.ToString(CultureInfo.InvariantCulture) + ")";
                                    analogPage = FindProjectPage(project, "/" + pageCounter) ??
                                        CreatePage(project, stationCfg.Plant, stationCfg.Location, pageCounter, pageTitle, frame: stationCfg.Frame);
                                    RecordPage(analogPage, createdOrder, createdSet);
                                    analogPages[pageIdx] = analogPage;
                                }
                                var analogCfg = ParseAnalogChannelConfig(validAnalog[a], stationCfg, slotIdx, defaults);
                                AddAnalogChannelLoop(analogPage, analogCfg);
                            }
                        }
                    }
                }
            }

            private static void ExecutePanelsStage(
                Project project,
                IDictionary<string, object> root,
                ProjectDefaults defaults,
                List<string> createdOrder,
                HashSet<string> createdSet)
            {
                object rawPanels = GetRaw(root, "panels");
                var list = rawPanels as IList;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var panelDict = list[i] as IDictionary<string, object>;
                        if (panelDict == null || !GetBool(panelDict, "enabled", true)) continue;
                        var res = BuildCabinetPanels(project, ParseCabinetPanelOptions(panelDict, defaults));
                        RecordPanelPages(res, createdOrder, createdSet);
                    }
                    return;
                }

                IDictionary<string, object> singlePanel = rawPanels as IDictionary<string, object>;
                var panelRes = BuildCabinetPanels(project, ParseCabinetPanelOptions(singlePanel, defaults));
                RecordPanelPages(panelRes, createdOrder, createdSet);
            }

            private static void RecordPanelPages(
                CabinetPanelResult res,
                List<string> createdOrder,
                HashSet<string> createdSet)
            {
                if (res == null || res.Pages == null) return;
                for (int i = 0; i < res.Pages.Count; i++)
                {
                    if (res.Pages[i] == null) continue;
                    if (res.Pages[i].Page != null)
                        RecordPage(res.Pages[i].Page, createdOrder, createdSet);
                    else if (!String.IsNullOrWhiteSpace(res.Pages[i].PageName))
                        RecordPageName(res.Pages[i].PageName, createdOrder, createdSet);
                }
            }

            // -----------------------------------------------------------------
            // Config Parsers (JSON -> Exact DSL Config Classes)
            // -----------------------------------------------------------------

            private static OverviewAndRoutingConfig ParseOverviewConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                var cfg = new OverviewAndRoutingConfig
                {
                    Plant = GetString(d, "plant") ?? defaults.Plant,
                    Location = (GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+'),
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    MechanicalDxfPath = ResolveRelativePath(GetString(d, "mechanicalDxfPath"), defaults.BaseDirectory),
                    MechanicalPageCounter = GetString(d, "mechanicalPageCounter"),
                    MechanicalTitle = GetString(d, "mechanicalTitle") ?? "设备机械布置总图",
                    MechanicalScaleNote = GetString(d, "mechanicalScaleNote"),
                    DxfEvidence = GetString(d, "dxfEvidence"),
                    RoutingPageCounter = GetString(d, "routingPageCounter"),
                    RoutingTitle = GetString(d, "routingTitle") ?? "设备分布与动力弱电走线总览",
                    IncludeLegend = GetBool(d, "includeLegend", true),
                    ZoneTitle = GetString(d, "zoneTitle"),
                    SummaryNotes = GetStringArray(d, "summaryNotes")
                };

                IList blocks = GetList(d, "blocks");
                if (blocks != null)
                {
                    var list = new List<OverviewBlockSpec>();
                    for (int i = 0; i < blocks.Count; i++)
                    {
                        var b = blocks[i] as IDictionary<string, object>;
                        if (b == null) continue;
                        list.Add(new OverviewBlockSpec
                        {
                            Id = GetString(b, "id"),
                            Label = GetString(b, "label"),
                            Category = GetString(b, "category"),
                            ShapeKind = GetString(b, "shapeKind"),
                            ZoneGroup = GetString(b, "zoneGroup"),
                            GridX = GetDouble(b, "gridX", 0.0),
                            GridY = GetDouble(b, "gridY", 0.0),
                            WidthMm = GetDouble(b, "widthMm", 0.0),
                            HeightMm = GetDouble(b, "heightMm", 0.0),
                            Note = GetString(b, "note"),
                            DashedBoundary = GetBool(b, "dashedBoundary", false)
                        });
                    }
                    cfg.Blocks = list.ToArray();
                }

                IList routes = GetList(d, "routes");
                if (routes != null)
                {
                    var list = new List<RoutingSegmentSpec>();
                    for (int i = 0; i < routes.Count; i++)
                    {
                        var r = routes[i] as IDictionary<string, object>;
                        if (r == null) continue;
                        list.Add(new RoutingSegmentSpec
                        {
                            FromBlockId = GetString(r, "fromBlockId"),
                            ToBlockId = GetString(r, "toBlockId"),
                            Kind = GetString(r, "kind"),
                            Label = GetString(r, "label"),
                            CableTag = GetString(r, "cableTag"),
                            Waypoints = GetPointArray(r, "waypoints")
                        });
                    }
                    cfg.Routes = list.ToArray();
                }

                return cfg;
            }

            private static MainAcInletConfig ParseMainAcInletConfig(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc,
                ProjectDefaults defaults)
            {
                var cfg = new MainAcInletConfig
                {
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    System = ParseEnum(GetString(d, "system"), AcInletSystem.ThreePhaseFiveWire),
                    BreakerPoles = GetInt(d, "breakerPoles", 0),
                    UpstreamTag = QualifyTag(GetString(d, "upstreamTag"), plant, fieldLoc),
                    UpstreamDescription = GetString(d, "upstreamDescription") ?? "上游配电接口",
                    UpstreamPart = GetString(d, "upstreamPart"),
                    UpstreamPins = GetStringArray(d, "upstreamPins"),
                    CableTag = QualifyTag(GetString(d, "cableTag"), plant, loc),
                    CableType = GetString(d, "cableType"),
                    CableLength = GetString(d, "cableLength"),
                    CablePart = GetString(d, "cablePart"),
                    CableCores = GetStringArray(d, "cableCores"),
                    CoreMap = defaults.CoreMap,
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc),
                    StripDescription = GetString(d, "stripDescription") ?? "总进线端子排",
                    Terminals = GetStringArray(d, "terminals"),
                    FeedTerminalPart = GetString(d, "feedTerminalPart"),
                    NeutralTerminalPart = GetString(d, "neutralTerminalPart"),
                    EarthTerminalPart = GetString(d, "earthTerminalPart"),
                    BreakerTag = QualifyTag(GetString(d, "breakerTag"), plant, loc),
                    BreakerPart = GetString(d, "breakerPart"),
                    BreakerDescription = GetString(d, "breakerDescription") ?? "总进线断路器",
                    BreakerPins = GetStringArray(d, "breakerPins"),
                    OutgoingNets = GetStringArray(d, "outgoingNets"),
                    WireColors = GetStringArray(d, "wireColors"),
                    StarSourceNets = GetStringArray(d, "starSourceNets"),
                    IncludeWarningBox = GetBool(d, "includeWarningBox", true),
                    WarningText = GetString(d, "warningText") ?? "进线侧带电\n检修前隔离上游电源并验电",
                    PinEvidence = GetString(d, "pinEvidence")
                };

                string inletLayoutText = GetString(d, "layoutStyle");
                if (inletLayoutText != null)
                    cfg.LayoutStyle = ParseEnum(inletLayoutText, cfg.LayoutStyle);
                string supplyCaption = GetString(d, "supplyCaption");
                if (supplyCaption != null)
                    cfg.SupplyCaption = supplyCaption;

                IDictionary<string, object> spdDict = GetDict(d, "spd");
                if (spdDict != null)
                {
                    cfg.Spd = new MainAcSpdConfig
                    {
                        Tag = QualifyTag(GetString(spdDict, "tag"), plant, loc),
                        PartNumber = GetString(spdDict, "partNumber"),
                        Description = GetString(spdDict, "description") ?? "浪涌保护器 SPD",
                        InputPins = GetStringArray(spdDict, "inputPins"),
                        EarthPin = GetString(spdDict, "earthPin"),
                        BackupBreakerTag = QualifyTag(GetString(spdDict, "backupBreakerTag"), plant, loc),
                        BackupBreakerPart = GetString(spdDict, "backupBreakerPart"),
                        BackupBreakerDescription = GetString(spdDict, "backupBreakerDescription") ?? "SPD 后备保护",
                        BackupBreakerPoles = GetInt(spdDict, "backupBreakerPoles", 0),
                        BackupBreakerPins = GetStringArray(spdDict, "backupBreakerPins")
                    };
                }
                return cfg;
            }

            private static AcFeederCombConfig ParseAcFeederConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                string loc = (GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+');

                var cfg = new AcFeederCombConfig
                {
                    Plant = plant,
                    Location = loc,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageCounter = GetInt(d, "startPageCounter", GetInt(d, "startPageNumber", 11)),
                    PageStep = GetInt(d, "pageStep", 1),
                    TitlePrefix = GetString(d, "titlePrefix") ?? "交流馈线分配",
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    BusNets = GetStringArray(d, "busNets"),
                    BusColors = GetStringArray(d, "busColors"),
                    ContinueBusRight = GetBool(d, "continueBusRight", false),
                    MinBranchPitchMm = GetDouble(d, "minBranchPitchMm", 0.0),
                    MaxBranchPitchMm = GetPositiveDouble(d, "maxBranchPitchMm", 80.0),
                    MaxBranchesPerPage = GetInt(d, "maxBranchesPerPage", 0),
                    PinEvidence = GetString(d, "pinEvidence")
                };

                IList branches = GetList(d, "branches");
                var list = new List<AcFeederBranch>();
                if (branches != null)
                {
                    for (int i = 0; i < branches.Count; i++)
                    {
                        var b = branches[i] as IDictionary<string, object>;
                        if (b == null) continue;
                        list.Add(new AcFeederBranch
                        {
                            BreakerTag = QualifyTag(GetString(b, "breakerTag"), plant, loc),
                            Poles = GetInt(b, "poles", 2),
                            BreakerPart = GetString(b, "breakerPart"),
                            Description = GetString(b, "description"),
                            BreakerPins = GetStringArray(b, "breakerPins"),
                            SourceNets = GetStringArray(b, "sourceNets"),
                            OutgoingNets = GetStringArray(b, "outgoingNets"),
                            OutgoingColors = GetStringArray(b, "outgoingColors"),
                            StarSourceNets = GetStringArray(b, "starSourceNets"),
                            IncludeNeutralBypass = GetBool(b, "includeNeutralBypass", false),
                            NeutralSourceNet = GetString(b, "neutralSourceNet"),
                            NeutralOutgoingNet = GetString(b, "neutralOutgoingNet"),
                            IncludePe = GetBool(b, "includePe", false),
                            PeSourceNet = GetString(b, "peSourceNet"),
                            PeOutgoingNet = GetString(b, "peOutgoingNet"),
                            Spare = GetBool(b, "spare", false)
                        });
                    }
                }
                cfg.Branches = list.ToArray();
                return cfg;
            }

            private static Power24VTreeConfig ParsePower24VTreeConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                var cfg = new Power24VTreeConfig
                {
                    Plant = plant,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageNumber = GetInt(d, "startPageNumber", 20),
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm)
                };

                IList supplies = GetList(d, "supplies");
                var supplyList = new List<Power24VSupplyUnitConfig>();
                if (supplies != null)
                {
                    for (int i = 0; i < supplies.Count; i++)
                    {
                        var s = supplies[i] as IDictionary<string, object>;
                        if (s == null) continue;
                        string loc = (GetString(s, "location") ?? defaults.Location).Trim().TrimStart('+');
                        int group = GetInt(s, "group", i + 1);
                        IDictionary<string, object> combDict = GetDict(s, "comb") ?? s;

                        var unit = new Power24VSupplyUnitConfig
                        {
                            PageNumber = GetInt(s, "pageNumber", 0),
                            Location = loc,
                            Title = GetString(s, "title") ?? "控制电源与直流分配",
                            Group = group,
                            FeedTerminalPart = GetString(s, "feedTerminalPart"),
                            NeutralTerminalPart = GetString(s, "neutralTerminalPart"),
                            EarthTerminalPart = GetString(s, "earthTerminalPart"),
                            StripDescription = GetString(s, "stripDescription"),
                            Comb = ParsePower24VCombConfig(combDict, plant, loc, group, defaults)
                        };

                        IList subList = GetList(s, "subDistributions");
                        if (subList != null && subList.Count > 0)
                        {
                            var subs = new List<Power24VSubDistributionSpec>();
                            for (int j = 0; j < subList.Count; j++)
                            {
                                var sub = subList[j] as IDictionary<string, object>;
                                if (sub == null) continue;
                                string targetLoc = (GetString(sub, "targetLocation") ?? loc).Trim().TrimStart('+');
                                var spec = new Power24VSubDistributionSpec
                                {
                                    ParentBranchNumber = GetInt(sub, "parentBranchNumber", 1),
                                    PageNumber = GetInt(sub, "pageNumber", 0),
                                    TargetLocation = targetLoc,
                                    SubStripTag = QualifyTag(GetString(sub, "subStripTag"), plant, targetLoc),
                                    SubPageTitle = GetString(sub, "subPageTitle"),
                                    FeedTerminalPart = GetString(sub, "feedTerminalPart") ?? unit.FeedTerminalPart,
                                    StripDescription = GetString(sub, "stripDescription"),
                                    PositiveColor = GetString(sub, "positiveColor") ?? "BU",
                                    ReturnColor = GetString(sub, "returnColor") ?? "BU",
                                    Note = GetString(sub, "note")
                                };
                                IList sbItems = GetList(sub, "subBranches");
                                var sbs = new List<Power24VSubBranchSpec>();
                                if (sbItems != null)
                                {
                                    for (int k = 0; k < sbItems.Count; k++)
                                    {
                                        var sb = sbItems[k] as IDictionary<string, object>;
                                        if (sb == null) continue;
                                        sbs.Add(new Power24VSubBranchSpec
                                        {
                                            SubNumber = GetInt(sb, "subNumber", k + 1),
                                            ReturnTerminal = GetString(sb, "returnTerminal"),
                                            PositiveTerminal = GetString(sb, "positiveTerminal"),
                                            Destination = GetString(sb, "destination"),
                                            Spare = GetBool(sb, "spare", false),
                                            PositiveTargets = GetInt(sb, "positiveTargets", 1),
                                            ReturnTargets = GetInt(sb, "returnTargets", 1)
                                        });
                                    }
                                }
                                spec.SubBranches = sbs.ToArray();
                                subs.Add(spec);
                            }
                            unit.SubDistributions = subs.ToArray();
                        }

                        supplyList.Add(unit);
                    }
                }
                cfg.Supplies = supplyList.ToArray();
                return cfg;
            }

            private static Power24VCombConfig ParsePower24VCombConfig(
                IDictionary<string, object> d,
                string plant,
                string loc,
                int defaultGroup,
                ProjectDefaults defaults)
            {
                var comb = new Power24VCombConfig
                {
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    Group = GetInt(d, "group", defaultGroup),
                    AcBreakerTag = QualifyTag(GetString(d, "acBreakerTag"), plant, loc),
                    SupplyTag = QualifyTag(GetString(d, "supplyTag"), plant, loc),
                    DcBreakerTag = QualifyTag(GetString(d, "dcBreakerTag"), plant, loc),
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc),
                    AcBreakerPart = GetString(d, "acBreakerPart"),
                    SupplyPart = GetString(d, "supplyPart"),
                    DcBreakerPart = GetString(d, "dcBreakerPart"),
                    AcNetworks = GetStringArray(d, "acNetworks"),
                    AcSupplyPins = GetStringArray(d, "acSupplyPins"),
                    AcBreakerPins = GetStringArray(d, "acBreakerPins"),
                    DcBreakerPins = GetStringArray(d, "dcBreakerPins"),
                    EarthNetwork = GetString(d, "earthNetwork"),
                    EarthPin = GetString(d, "earthPin"),
                    ReturnPin = GetString(d, "returnPin"),
                    PositivePin = GetString(d, "positivePin"),
                    ClassII = GetBool(d, "classII", false),
                    PinEvidence = GetString(d, "pinEvidence"),
                    Note = GetString(d, "note") ?? "左 0 V / 右 +24 V",
                    ReturnColor = GetString(d, "returnColor") ?? "BU",
                    PositiveColor = GetString(d, "positiveColor") ?? "BU"
                };

                string combLayoutText = GetString(d, "layoutStyle");
                if (combLayoutText != null)
                    comb.LayoutStyle = ParseEnum(combLayoutText, comb.LayoutStyle);
                string supplyMacroPath = ResolveAssetPath(GetString(d, "supplyMacroPath"), defaults);
                if (supplyMacroPath != null)
                    comb.SupplyMacroPath = supplyMacroPath;
                int supplyMacroVar;
                if (TryGetInt(d, "supplyMacroVariant", out supplyMacroVar))
                    comb.SupplyMacroVariant = supplyMacroVar;
                string wireCrossSection = GetString(d, "wireCrossSection");
                if (wireCrossSection != null)
                    comb.WireCrossSection = wireCrossSection;
                string[] combNoteLines = GetStringArray(d, "noteLines");
                if (combNoteLines != null)
                    comb.NoteLines = combNoteLines;
                string returnGroupCaption = GetString(d, "returnGroupCaption");
                if (returnGroupCaption != null)
                    comb.ReturnGroupCaption = returnGroupCaption;
                string positiveGroupCaption = GetString(d, "positiveGroupCaption");
                if (positiveGroupCaption != null)
                    comb.PositiveGroupCaption = positiveGroupCaption;

                IList branches = GetList(d, "branches");
                var list = new List<PowerCombBranch>();
                if (branches != null)
                {
                    for (int i = 0; i < branches.Count; i++)
                    {
                        var b = branches[i] as IDictionary<string, object>;
                        if (b == null) continue;
                        list.Add(new PowerCombBranch
                        {
                            Number = GetInt(b, "number", i + 1),
                            ReturnTerminal = GetString(b, "returnTerminal"),
                            PositiveTerminal = GetString(b, "positiveTerminal"),
                            Destination = GetString(b, "destination"),
                            Spare = GetBool(b, "spare", false),
                            ReturnTargets = GetInt(b, "returnTargets", 1),
                            PositiveTargets = GetInt(b, "positiveTargets", 1)
                        });
                    }
                }
                comb.Branches = list.ToArray();
                return comb;
            }

            private static CabinetUtilityBatchConfig ParseCabinetUtilityBatchConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                var batch = new CabinetUtilityBatchConfig
                {
                    Plant = plant,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageNumber = GetInt(d, "startPageNumber", 30),
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm)
                };

                IList pages = GetList(d, "pages");
                var list = new List<CabinetUtilityPageSpec>();
                if (pages != null)
                {
                    for (int i = 0; i < pages.Count; i++)
                    {
                        var p = pages[i] as IDictionary<string, object>;
                        if (p == null) continue;
                        string loc = (GetString(p, "location") ?? defaults.Location).Trim().TrimStart('+');
                        IDictionary<string, object> u = GetDict(p, "utility") ?? p;
                        list.Add(new CabinetUtilityPageSpec
                        {
                            PageNumber = GetInt(p, "pageNumber", 0),
                            Location = loc,
                            Title = GetString(p, "title") ?? "柜内辅助及维护电源",
                            Utility = ParseCabinetUtilityConfig(u, plant, loc, defaults)
                        });
                    }
                }
                batch.Pages = list.ToArray();
                return batch;
            }

            private static CabinetUtilityConfig ParseCabinetUtilityConfig(
                IDictionary<string, object> u,
                string plant,
                string loc,
                ProjectDefaults defaults)
            {
                return new CabinetUtilityConfig
                {
                    BottomLeft = GetPoint(u, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(u, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(u, "gridMm", defaults.GridMm),
                    IncomingPhaseNet = GetString(u, "incomingPhaseNet") ?? "1L1",
                    IncomingNeutralNet = GetString(u, "incomingNeutralNet") ?? "N",
                    EarthNet = GetString(u, "earthNet") ?? "PE",
                    MainBreakerTag = QualifyTag(GetString(u, "mainBreakerTag"), plant, loc),
                    MainBreakerPart = GetString(u, "mainBreakerPart"),
                    MainBreakerPoles = GetInt(u, "mainBreakerPoles", 2),
                    MainBreakerPins = GetStringArray(u, "mainBreakerPins"),
                    MainBreakerDescription = GetString(u, "mainBreakerDescription") ?? "辅助总断路器",
                    StripTag = QualifyTag(GetString(u, "stripTag"), plant, loc),
                    StripDescription = GetString(u, "stripDescription") ?? "柜内辅助端子排",
                    FeedTerminalPart = GetString(u, "feedTerminalPart"),
                    NeutralTerminalPart = GetString(u, "neutralTerminalPart"),
                    EarthTerminalPart = GetString(u, "earthTerminalPart"),
                    HasTransformer = GetBool(u, "hasTransformer", false),
                    TransformerTag = QualifyTag(GetString(u, "transformerTag"), plant, loc),
                    TransformerPart = GetString(u, "transformerPart"),
                    TransformerDescription = GetString(u, "transformerDescription") ?? "控制变压器",
                    PrimaryPins = GetStringArray(u, "primaryPins"),
                    SecondaryPins = GetStringArray(u, "secondaryPins"),
                    PrimaryFeedNets = GetStringArray(u, "primaryFeedNets"),
                    SecondaryPhaseNet = GetString(u, "secondaryPhaseNet"),
                    SecondaryNeutralNet = GetString(u, "secondaryNeutralNet"),
                    HasCabinetLight = GetBool(u, "hasCabinetLight", false),
                    LightBreakerTag = QualifyTag(GetString(u, "lightBreakerTag"), plant, loc),
                    LightBreakerPart = GetString(u, "lightBreakerPart"),
                    LightBreakerPoles = GetInt(u, "lightBreakerPoles", 1),
                    LightBreakerPins = GetStringArray(u, "lightBreakerPins"),
                    DoorSwitchTag = QualifyTag(GetString(u, "doorSwitchTag"), plant, loc),
                    DoorSwitchPart = GetString(u, "doorSwitchPart"),
                    DoorSwitchPins = GetStringArray(u, "doorSwitchPins"),
                    DoorSwitchNormallyClosed = GetBool(u, "doorSwitchNormallyClosed", true),
                    LightTag = QualifyTag(GetString(u, "lightTag"), plant, loc),
                    LightPart = GetString(u, "lightPart"),
                    LightPins = GetStringArray(u, "lightPins"),
                    LightDescription = GetString(u, "lightDescription") ?? "柜内照明灯",
                    HasServiceSocket = GetBool(u, "hasServiceSocket", false),
                    SocketBreakerTag = QualifyTag(GetString(u, "socketBreakerTag"), plant, loc),
                    SocketBreakerPart = GetString(u, "socketBreakerPart"),
                    SocketBreakerPoles = GetInt(u, "socketBreakerPoles", 1),
                    SocketBreakerPins = GetStringArray(u, "socketBreakerPins"),
                    SocketTag = QualifyTag(GetString(u, "socketTag"), plant, loc),
                    SocketPart = GetString(u, "socketPart"),
                    SocketPins = GetStringArray(u, "socketPins"),
                    SocketDescription = GetString(u, "socketDescription") ?? "维护插座",
                    HasCoolingFan = GetBool(u, "hasCoolingFan", false),
                    FanBreakerTag = QualifyTag(GetString(u, "fanBreakerTag"), plant, loc),
                    FanBreakerPart = GetString(u, "fanBreakerPart"),
                    FanBreakerPoles = GetInt(u, "fanBreakerPoles", 1),
                    FanBreakerPins = GetStringArray(u, "fanBreakerPins"),
                    FanThermostatTag = QualifyTag(GetString(u, "fanThermostatTag"), plant, loc),
                    FanThermostatPart = GetString(u, "fanThermostatPart"),
                    FanThermostatPins = GetStringArray(u, "fanThermostatPins"),
                    FanThermostatNormallyClosed = GetBool(u, "fanThermostatNormallyClosed", false),
                    FanTag = QualifyTag(GetString(u, "fanTag"), plant, loc),
                    FanPart = GetString(u, "fanPart"),
                    FanPins = GetStringArray(u, "fanPins"),
                    FanDescription = GetString(u, "fanDescription") ?? "柜体散热风扇",
                    HasCabinetHeater = GetBool(u, "hasCabinetHeater", false),
                    HeaterBreakerTag = QualifyTag(GetString(u, "heaterBreakerTag"), plant, loc),
                    HeaterBreakerPart = GetString(u, "heaterBreakerPart"),
                    HeaterBreakerPoles = GetInt(u, "heaterBreakerPoles", 1),
                    HeaterBreakerPins = GetStringArray(u, "heaterBreakerPins"),
                    HeaterThermostatTag = QualifyTag(GetString(u, "heaterThermostatTag"), plant, loc),
                    HeaterThermostatPart = GetString(u, "heaterThermostatPart"),
                    HeaterThermostatPins = GetStringArray(u, "heaterThermostatPins"),
                    HeaterThermostatNormallyClosed = GetBool(u, "heaterThermostatNormallyClosed", true),
                    HeaterTag = QualifyTag(GetString(u, "heaterTag"), plant, loc),
                    HeaterPart = GetString(u, "heaterPart"),
                    HeaterPins = GetStringArray(u, "heaterPins"),
                    HeaterDescription = GetString(u, "heaterDescription") ?? "柜内防凝露加热器",
                    PinEvidence = GetString(u, "pinEvidence")
                };
            }

            private static DriveBatchConfig ParseDriveBatchConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults,
                string batchFeedPart,
                string batchEarthPart,
                string batchStripDesc,
                List<Tuple<string, string, string>> entryTerminalMeta)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                string loc = (GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+');
                string fieldLoc = (GetString(d, "fieldLocation") ?? defaults.FieldLocation).Trim().TrimStart('+');

                var cfg = new DriveBatchConfig
                {
                    Plant = plant,
                    Location = loc,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageCounter = GetInt(d, "startPageCounter", GetInt(d, "startPageNumber", 50)),
                    PageStep = GetInt(d, "pageStep", 1),
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    MaxDirectOnLinePerPage = GetInt(d, "maxDirectOnLinePerPage", 3),
                    MaxReversingPerPage = GetInt(d, "maxReversingPerPage", 2),
                    DirectOnLineMinPitchMm = GetPositiveDouble(d, "directOnLineMinPitchMm", 80.0),
                    DirectOnLineMaxPitchMm = GetPositiveDouble(d, "directOnLineMaxPitchMm", 124.0),
                    ReversingMinPitchMm = GetPositiveDouble(d, "reversingMinPitchMm", 120.0),
                    ReversingMaxPitchMm = GetPositiveDouble(d, "reversingMaxPitchMm", 180.0),
                    GroupByKind = GetBool(d, "groupByKind", true)
                };

                IList entries = GetList(d, "entries");
                var list = new List<DriveBatchEntry>();
                if (entries != null)
                {
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var e = entries[i] as IDictionary<string, object>;
                        if (e == null) continue;
                        DriveKind kind = ParseEnum(GetString(e, "kind"), DriveKind.DirectOnLine);
                        var entry = new DriveBatchEntry
                        {
                            Kind = kind,
                            Label = GetString(e, "label")
                        };

                        string entryFeed = GetString(e, "feedTerminalPart") ?? batchFeedPart;
                        string entryEarth = GetString(e, "earthTerminalPart") ?? batchEarthPart;
                        string entryStripDesc = GetString(e, "stripDescription") ?? batchStripDesc;

                        switch (kind)
                        {
                            case DriveKind.DirectOnLine:
                                IDictionary<string, object> dol = GetDict(e, "directOnLine") ?? e;
                                entryFeed = GetString(dol, "feedTerminalPart") ?? entryFeed;
                                entryEarth = GetString(dol, "earthTerminalPart") ?? entryEarth;
                                entryStripDesc = GetString(dol, "stripDescription") ?? entryStripDesc;
                                entry.DirectOnLine = ParseMotorStarterConfig(dol, plant, loc, fieldLoc, defaults);
                                break;
                            case DriveKind.Reversing:
                                IDictionary<string, object> rev = GetDict(e, "reversing") ?? e;
                                entryFeed = GetString(rev, "feedTerminalPart") ?? entryFeed;
                                entryEarth = GetString(rev, "earthTerminalPart") ?? entryEarth;
                                entryStripDesc = GetString(rev, "stripDescription") ?? entryStripDesc;
                                entry.Reversing = ParseReversingStarterConfig(rev, plant, loc, fieldLoc, defaults);
                                break;
                            case DriveKind.StarDelta:
                                IDictionary<string, object> sd = GetDict(e, "starDelta") ?? e;
                                entryFeed = GetString(sd, "feedTerminalPart") ?? entryFeed;
                                entryEarth = GetString(sd, "earthTerminalPart") ?? entryEarth;
                                entryStripDesc = GetString(sd, "stripDescription") ?? entryStripDesc;
                                entry.StarDelta = ParseStarDeltaStarterConfig(sd, plant, loc, fieldLoc, defaults);
                                break;
                            case DriveKind.Vfd:
                                entry.Vfd = ParseVfdDriveConfig(GetDict(e, "vfd") ?? e, plant, loc, fieldLoc, defaults);
                                if (String.IsNullOrWhiteSpace(entry.Vfd.FeedTerminalPart))
                                    entry.Vfd.FeedTerminalPart = entryFeed;
                                if (String.IsNullOrWhiteSpace(entry.Vfd.EarthTerminalPart))
                                    entry.Vfd.EarthTerminalPart = entryEarth;
                                break;
                            case DriveKind.Servo:
                                entry.Servo = ParseServoDriveConfig(GetDict(e, "servo") ?? e, plant, loc, fieldLoc, defaults);
                                break;
                        }

                        entryTerminalMeta.Add(Tuple.Create(entryFeed, entryEarth, entryStripDesc));
                        list.Add(entry);
                    }
                }
                cfg.Entries = list.ToArray();
                return cfg;
            }

            private static MotorStarterColumnConfig ParseMotorStarterConfig(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc,
                ProjectDefaults defaults)
            {
                return new MotorStarterColumnConfig
                {
                    Origin = GetPoint(d, "origin", new PointD(0.0, 0.0)),
                    BreakerTag = QualifyTag(GetString(d, "breakerTag"), plant, loc),
                    ContactorTag = QualifyTag(GetString(d, "contactorTag"), plant, loc),
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc),
                    CableTag = QualifyTag(GetString(d, "cableTag"), plant, loc),
                    MotorTag = QualifyTag(GetString(d, "motorTag"), plant, fieldLoc),
                    BreakerPart = GetString(d, "breakerPart"),
                    ContactorPart = GetString(d, "contactorPart"),
                    MotorPart = GetString(d, "motorPart"),
                    CablePart = GetString(d, "cablePart"),
                    CableType = GetString(d, "cableType"),
                    CableLength = GetString(d, "cableLength"),
                    PinEvidence = GetString(d, "pinEvidence"),
                    ProtectionDescription = GetString(d, "protectionDescription"),
                    MotorDescription = GetString(d, "motorDescription"),
                    Incoming = GetStringArray(d, "incoming"),
                    Terminals = GetStringArray(d, "terminals"),
                    Cores = GetStringArray(d, "cores"),
                    BreakerPins = GetStringArray(d, "breakerPins"),
                    MainContactPins = GetStringArray(d, "mainContactPins"),
                    MotorPins = GetStringArray(d, "motorPins") ?? new[] { "U", "V", "W", "PE" },
                    CoilPins = GetStringArray(d, "coilPins") ?? new[] { "A1", "A2" },
                    CoilCommand = GetString(d, "coilCommand"),
                    CoilReturn = GetString(d, "coilReturn"),
                    FieldLocationCaption = GetString(d, "fieldLocationCaption"),
                    NoteLines = GetStringArray(d, "noteLines"),
                    CoreMap = defaults.CoreMap
                };
            }

            private static ReversingStarterConfig ParseReversingStarterConfig(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc,
                ProjectDefaults defaults)
            {
                return new ReversingStarterConfig
                {
                    Origin = GetPoint(d, "origin", new PointD(0.0, 0.0)),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    BreakerTag = QualifyTag(GetString(d, "breakerTag"), plant, loc),
                    BreakerPart = GetString(d, "breakerPart"),
                    ProtectionDescription = GetString(d, "protectionDescription") ?? "正反转电机保护",
                    ForwardContactorTag = QualifyTag(GetString(d, "forwardContactorTag"), plant, loc),
                    ForwardContactorPart = GetString(d, "forwardContactorPart"),
                    ReverseContactorTag = QualifyTag(GetString(d, "reverseContactorTag"), plant, loc),
                    ReverseContactorPart = GetString(d, "reverseContactorPart"),
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc),
                    CableTag = QualifyTag(GetString(d, "cableTag"), plant, loc),
                    CablePart = GetString(d, "cablePart"),
                    CableType = GetString(d, "cableType"),
                    CableLength = GetString(d, "cableLength"),
                    MotorTag = QualifyTag(GetString(d, "motorTag"), plant, fieldLoc),
                    MotorPart = GetString(d, "motorPart"),
                    MotorDescription = GetString(d, "motorDescription"),
                    Incoming = GetStringArray(d, "incoming"),
                    BreakerPins = GetStringArray(d, "breakerPins"),
                    ForwardMainPins = GetStringArray(d, "forwardMainPins"),
                    ReverseMainPins = GetStringArray(d, "reverseMainPins"),
                    ForwardCoilPins = GetStringArray(d, "forwardCoilPins") ?? new[] { "A1", "A2" },
                    ReverseCoilPins = GetStringArray(d, "reverseCoilPins") ?? new[] { "A1", "A2" },
                    ForwardInterlockPins = GetStringArray(d, "forwardInterlockPins") ?? new[] { "21", "22" },
                    ReverseInterlockPins = GetStringArray(d, "reverseInterlockPins") ?? new[] { "21", "22" },
                    ForwardCommandNet = GetString(d, "forwardCommandNet"),
                    ReverseCommandNet = GetString(d, "reverseCommandNet"),
                    CoilReturnNet = GetString(d, "coilReturnNet"),
                    Terminals = GetStringArray(d, "terminals"),
                    Cores = GetStringArray(d, "cores"),
                    MotorPins = GetStringArray(d, "motorPins") ?? new[] { "U", "V", "W", "PE" },
                    CoreMap = defaults.CoreMap,
                    PinEvidence = GetString(d, "pinEvidence")
                };
            }

            private static StarDeltaStarterConfig ParseStarDeltaStarterConfig(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc,
                ProjectDefaults defaults)
            {
                return new StarDeltaStarterConfig
                {
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    BreakerTag = QualifyTag(GetString(d, "breakerTag"), plant, loc),
                    BreakerPart = GetString(d, "breakerPart"),
                    ProtectionDescription = GetString(d, "protectionDescription") ?? "星三角降压启动保护",
                    MainContactorTag = QualifyTag(GetString(d, "mainContactorTag"), plant, loc),
                    MainContactorPart = GetString(d, "mainContactorPart"),
                    DeltaContactorTag = QualifyTag(GetString(d, "deltaContactorTag"), plant, loc),
                    DeltaContactorPart = GetString(d, "deltaContactorPart"),
                    StarContactorTag = QualifyTag(GetString(d, "starContactorTag"), plant, loc),
                    StarContactorPart = GetString(d, "starContactorPart"),
                    TimerTag = QualifyTag(GetString(d, "timerTag"), plant, loc),
                    TimerPart = GetString(d, "timerPart"),
                    TimerDescription = GetString(d, "timerDescription") ?? "星三角时间继电器",
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc),
                    CableTag = QualifyTag(GetString(d, "cableTag"), plant, loc),
                    CablePart = GetString(d, "cablePart"),
                    CableType = GetString(d, "cableType"),
                    CableLength = GetString(d, "cableLength"),
                    MotorTag = QualifyTag(GetString(d, "motorTag"), plant, fieldLoc),
                    MotorPart = GetString(d, "motorPart"),
                    MotorDescription = GetString(d, "motorDescription"),
                    Incoming = GetStringArray(d, "incoming"),
                    BreakerPins = GetStringArray(d, "breakerPins"),
                    MainContactorPins = GetStringArray(d, "mainContactorPins"),
                    DeltaContactorPins = GetStringArray(d, "deltaContactorPins"),
                    StarContactorPins = GetStringArray(d, "starContactorPins"),
                    MainCoilPins = GetStringArray(d, "mainCoilPins") ?? new[] { "A1", "A2" },
                    DeltaCoilPins = GetStringArray(d, "deltaCoilPins") ?? new[] { "A1", "A2" },
                    StarCoilPins = GetStringArray(d, "starCoilPins") ?? new[] { "A1", "A2" },
                    TimerCoilPins = GetStringArray(d, "timerCoilPins") ?? new[] { "A1", "A2" },
                    TimerStarPins = GetStringArray(d, "timerStarPins") ?? new[] { "15", "16" },
                    TimerDeltaPins = GetStringArray(d, "timerDeltaPins") ?? new[] { "25", "28" },
                    StarInterlockPins = GetStringArray(d, "starInterlockPins") ?? new[] { "21", "22" },
                    DeltaInterlockPins = GetStringArray(d, "deltaInterlockPins") ?? new[] { "21", "22" },
                    StartCommandNet = GetString(d, "startCommandNet"),
                    CoilReturnNet = GetString(d, "coilReturnNet"),
                    Terminals = GetStringArray(d, "terminals"),
                    Cores = GetStringArray(d, "cores"),
                    MotorPrimaryPins = GetStringArray(d, "motorPrimaryPins") ?? new[] { "U1", "V1", "W1" },
                    MotorSecondaryPins = GetStringArray(d, "motorSecondaryPins") ?? new[] { "W2", "U2", "V2" },
                    MotorEarthPin = GetString(d, "motorEarthPin") ?? "PE",
                    CoreMap = defaults.CoreMap,
                    PinEvidence = GetString(d, "pinEvidence")
                };
            }

            private static VfdDriveConfig ParseVfdDriveConfig(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc,
                ProjectDefaults defaults)
            {
                var cfg = new VfdDriveConfig
                {
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    PowerSupply = ParseEnum(GetString(d, "powerSupply"), DrivePowerSupplyKind.ThreePhase),
                    DriveTag = QualifyTag(GetString(d, "driveTag"), plant, loc),
                    DrivePart = GetString(d, "drivePart"),
                    DriveDescription = GetString(d, "driveDescription") ?? "变频器",
                    BreakerTag = QualifyTag(GetString(d, "breakerTag"), plant, loc),
                    BreakerPart = GetString(d, "breakerPart"),
                    BreakerDescription = GetString(d, "breakerDescription") ?? "变频器主开关",
                    BreakerPins = GetStringArray(d, "breakerPins"),
                    ContactorTag = QualifyTag(GetString(d, "contactorTag"), plant, loc),
                    ContactorPart = GetString(d, "contactorPart"),
                    ContactorMainPins = GetStringArray(d, "contactorMainPins"),
                    ContactorCoilPins = GetStringArray(d, "contactorCoilPins") ?? new[] { "A1", "A2" },
                    ContactorCoilCommandNet = GetString(d, "contactorCoilCommandNet"),
                    ContactorCoilReturnNet = GetString(d, "contactorCoilReturnNet"),
                    PowerIncomingNets = GetStringArray(d, "powerIncomingNets"),
                    EarthIncomingNet = GetString(d, "earthIncomingNet") ?? "PE",
                    PowerInputPins = GetStringArray(d, "powerInputPins"),
                    InputEarthPin = GetString(d, "inputEarthPin"),
                    PowerOutputPins = GetStringArray(d, "powerOutputPins") ?? new[] { "U", "V", "W", "PE" },
                    ControlPins = ParseVfdControlPins(GetList(d, "controlPins")),
                    NetworkPorts = ParseDriveNetworkPorts(GetList(d, "networkPorts"), plant, loc),
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc),
                    Terminals = GetStringArray(d, "terminals"),
                    FeedTerminalPart = GetString(d, "feedTerminalPart"),
                    EarthTerminalPart = GetString(d, "earthTerminalPart"),
                    CableTag = QualifyTag(GetString(d, "cableTag"), plant, loc),
                    CableType = GetString(d, "cableType"),
                    CableLength = GetString(d, "cableLength"),
                    CablePart = GetString(d, "cablePart"),
                    CableCores = GetStringArray(d, "cableCores"),
                    ShieldedMotorCable = GetBool(d, "shieldedMotorCable", true),
                    CoreMap = defaults.CoreMap,
                    MotorTag = QualifyTag(GetString(d, "motorTag"), plant, fieldLoc),
                    MotorPart = GetString(d, "motorPart"),
                    MotorDescription = GetString(d, "motorDescription") ?? "三相异步电机",
                    MotorPins = GetStringArray(d, "motorPins") ?? new[] { "U", "V", "W", "PE" },
                    PowerPinPitchMm = GetPositiveDouble(d, "powerPinPitchMm", 8.0),
                    ControlPinPitchMm = GetPositiveDouble(d, "controlPinPitchMm", 12.0),
                    SectionGapMm = GetPositiveDouble(d, "sectionGapMm", 16.0),
                    SidePaddingMm = GetPositiveDouble(d, "sidePaddingMm", 8.0),
                    MinBoxWidthMm = GetPositiveDouble(d, "minBoxWidthMm", 40.0),
                    BoxHeightMm = GetPositiveDouble(d, "boxHeightMm", 24.0),
                    PinEvidence = GetString(d, "pinEvidence"),
                    DriveMacroPath = ResolveAssetPath(GetString(d, "driveMacroPath"), defaults),
                    NoteLines = GetStringArray(d, "noteLines")
                };

                int vfdMacroVar;
                if (TryGetInt(d, "driveMacroVariant", out vfdMacroVar))
                    cfg.DriveMacroVariant = vfdMacroVar;

                IDictionary<string, object> br = GetDict(d, "brakeResistor");
                if (br != null)
                {
                    cfg.BrakeResistor = new VfdBrakeResistorConfig
                    {
                        Tag = QualifyTag(GetString(br, "tag"), plant, loc),
                        PartNumber = GetString(br, "partNumber"),
                        Description = GetString(br, "description") ?? "制动电阻",
                        DrivePins = GetStringArray(br, "drivePins"),
                        ResistorPins = GetStringArray(br, "resistorPins")
                    };
                }
                return cfg;
            }

            private static ServoDriveConfig ParseServoDriveConfig(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc,
                ProjectDefaults defaults)
            {
                var cfg = new ServoDriveConfig
                {
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    PowerSupply = ParseEnum(GetString(d, "powerSupply"), DrivePowerSupplyKind.ThreePhase),
                    DriveTag = QualifyTag(GetString(d, "driveTag"), plant, loc),
                    DrivePart = GetString(d, "drivePart"),
                    DriveDescription = GetString(d, "driveDescription") ?? "伺服驱动器",
                    BreakerTag = QualifyTag(GetString(d, "breakerTag"), plant, loc),
                    BreakerPart = GetString(d, "breakerPart"),
                    BreakerDescription = GetString(d, "breakerDescription") ?? "伺服动力断路器",
                    BreakerPins = GetStringArray(d, "breakerPins"),
                    PowerIncomingNets = GetStringArray(d, "powerIncomingNets"),
                    EarthIncomingNet = GetString(d, "earthIncomingNet") ?? "PE",
                    PowerInputPins = GetStringArray(d, "powerInputPins"),
                    InputEarthPin = GetString(d, "inputEarthPin"),
                    ControlPowerNets = GetStringArray(d, "controlPowerNets"),
                    ControlPowerPins = GetStringArray(d, "controlPowerPins"),
                    ControlBreakerTag = QualifyTag(GetString(d, "controlBreakerTag"), plant, loc),
                    ControlBreakerPart = GetString(d, "controlBreakerPart"),
                    ControlBreakerPins = GetStringArray(d, "controlBreakerPins"),
                    MotorOutputPins = GetStringArray(d, "motorOutputPins") ?? new[] { "U", "V", "W", "PE" },
                    MotorTag = QualifyTag(GetString(d, "motorTag"), plant, fieldLoc),
                    MotorPart = GetString(d, "motorPart"),
                    MotorDescription = GetString(d, "motorDescription") ?? "伺服电机",
                    MotorPins = GetStringArray(d, "motorPins") ?? new[] { "U", "V", "W", "PE" },
                    PowerCableTag = QualifyTag(GetString(d, "powerCableTag"), plant, loc),
                    PowerCableType = GetString(d, "powerCableType"),
                    PowerCableLength = GetString(d, "powerCableLength"),
                    PowerCablePart = GetString(d, "powerCablePart"),
                    PowerCableCores = GetStringArray(d, "powerCableCores"),
                    CoreMap = defaults.CoreMap,
                    NetworkPorts = ParseDriveNetworkPorts(GetList(d, "networkPorts"), plant, loc),
                    AuxControlPins = ParseVfdControlPins(GetList(d, "auxControlPins")),
                    PowerPinPitchMm = GetPositiveDouble(d, "powerPinPitchMm", 8.0),
                    ControlPinPitchMm = GetPositiveDouble(d, "controlPinPitchMm", 12.0),
                    SectionGapMm = GetPositiveDouble(d, "sectionGapMm", 16.0),
                    SidePaddingMm = GetPositiveDouble(d, "sidePaddingMm", 8.0),
                    MinBoxWidthMm = GetPositiveDouble(d, "minBoxWidthMm", 48.0),
                    BoxHeightMm = GetPositiveDouble(d, "boxHeightMm", 24.0),
                    PinEvidence = GetString(d, "pinEvidence"),
                    DriveMacroPath = ResolveAssetPath(GetString(d, "driveMacroPath"), defaults),
                    KitNote = GetString(d, "kitNote"),
                    FieldLocationCaption = GetString(d, "fieldLocationCaption"),
                    HarnessCheckNotes = GetStringArray(d, "harnessCheckNotes")
                };

                int servoMacroVar;
                if (TryGetInt(d, "driveMacroVariant", out servoMacroVar))
                    cfg.DriveMacroVariant = servoMacroVar;

                IDictionary<string, object> brake = GetDict(d, "brake");
                if (brake != null)
                {
                    cfg.Brake = new ServoBrakeConfig
                    {
                        RelayTag = QualifyTag(GetString(brake, "relayTag"), plant, loc),
                        RelayPart = GetString(brake, "relayPart"),
                        RelayDescription = GetString(brake, "relayDescription") ?? "抱闸中间继电器",
                        DriveBrakeCommandPins = GetStringArray(brake, "driveBrakeCommandPins"),
                        CoilCommandNet = GetString(brake, "coilCommandNet"),
                        CoilReturnNet = GetString(brake, "coilReturnNet"),
                        RelayCoilPins = GetStringArray(brake, "relayCoilPins") ?? new[] { "A1", "A2" },
                        RelayContactPins = GetStringArray(brake, "relayContactPins") ?? new[] { "13", "14" },
                        BrakeSupplyNet = GetString(brake, "brakeSupplyNet"),
                        BrakeReturnNet = GetString(brake, "brakeReturnNet"),
                        BrakeCoilTag = QualifyTag(GetString(brake, "brakeCoilTag"), plant, fieldLoc),
                        BrakeDescription = GetString(brake, "brakeDescription") ?? "伺服抱闸",
                        MotorBrakePins = GetStringArray(brake, "motorBrakePins"),
                        CompositePowerCable = GetBool(brake, "compositePowerCable", false),
                        BrakeCableTag = QualifyTag(GetString(brake, "brakeCableTag"), plant, loc),
                        BrakeCableType = GetString(brake, "brakeCableType"),
                        BrakeCableLength = GetString(brake, "brakeCableLength"),
                        BrakeCablePart = GetString(brake, "brakeCablePart"),
                        BrakeCableCores = GetStringArray(brake, "brakeCableCores")
                    };
                }

                IDictionary<string, object> enc = GetDict(d, "encoder");
                if (enc != null)
                {
                    cfg.Encoder = new ServoEncoderConfig
                    {
                        CableTag = QualifyTag(GetString(enc, "cableTag"), plant, loc),
                        CableType = GetString(enc, "cableType"),
                        CableLength = GetString(enc, "cableLength"),
                        CablePart = GetString(enc, "cablePart"),
                        WireCount = GetInt(enc, "wireCount", 0),
                        DrivePins = GetStringArray(enc, "drivePins"),
                        MotorEncoderPins = GetStringArray(enc, "motorEncoderPins"),
                        CoreIds = GetStringArray(enc, "coreIds"),
                        EncoderTag = QualifyTag(GetString(enc, "encoderTag"), plant, fieldLoc),
                        EncoderPart = GetString(enc, "encoderPart"),
                        EncoderDescription = GetString(enc, "encoderDescription") ?? "伺服编码器",
                        UseStrandHarness = GetBool(enc, "useStrandHarness", true)
                    };
                }

                IDictionary<string, object> sto = GetDict(d, "sto");
                if (sto != null)
                {
                    cfg.Sto = new ServoStoConfig
                    {
                        Channel1Pin = GetString(sto, "channel1Pin"),
                        Channel1Net = GetString(sto, "channel1Net"),
                        Channel2Pin = GetString(sto, "channel2Pin"),
                        Channel2Net = GetString(sto, "channel2Net"),
                        CommonPins = GetStringArray(sto, "commonPins") ?? new string[0],
                        CommonNets = GetStringArray(sto, "commonNets") ?? new string[0],
                        Side = ParseEnum(GetString(sto, "side"), PinEdgeSide.Top)
                    };
                }

                return cfg;
            }

            private static VfdControlPin[] ParseVfdControlPins(IList items)
            {
                if (items == null) return new VfdControlPin[0];
                var list = new List<VfdControlPin>();
                for (int i = 0; i < items.Count; i++)
                {
                    var p = items[i] as IDictionary<string, object>;
                    if (p == null) continue;
                    list.Add(new VfdControlPin
                    {
                        Pin = GetString(p, "pin"),
                        SignalNet = GetString(p, "signalNet"),
                        Description = GetString(p, "description"),
                        Side = ParseEnum(GetString(p, "side"), PinEdgeSide.Top),
                        WireColor = GetString(p, "wireColor"),
                        IsStarSource = GetBool(p, "isStarSource", false)
                    });
                }
                return list.ToArray();
            }

            private static DriveNetworkPort[] ParseDriveNetworkPorts(IList items, string plant, string loc)
            {
                if (items == null) return new DriveNetworkPort[0];
                var list = new List<DriveNetworkPort>();
                for (int i = 0; i < items.Count; i++)
                {
                    var p = items[i] as IDictionary<string, object>;
                    if (p == null) continue;
                    list.Add(new DriveNetworkPort
                    {
                        PortPin = GetString(p, "portPin"),
                        PeerNet = GetString(p, "peerNet"),
                        CableTag = QualifyTag(GetString(p, "cableTag"), plant, loc),
                        CableType = GetString(p, "cableType"),
                        Description = GetString(p, "description"),
                        Side = ParseEnum(GetString(p, "side"), PinEdgeSide.Bottom),
                        IsStarSource = GetBool(p, "isStarSource", false)
                    });
                }
                return list.ToArray();
            }

            private static MultiPinHarnessBatchConfig ParseHarnessBatchConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                var batch = new MultiPinHarnessBatchConfig
                {
                    Plant = plant,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageNumber = GetInt(d, "startPageNumber", 90),
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm)
                };

                IList pages = GetList(d, "pages");
                var list = new List<MultiPinHarnessPageSpec>();
                if (pages != null)
                {
                    for (int i = 0; i < pages.Count; i++)
                    {
                        var p = pages[i] as IDictionary<string, object>;
                        if (p == null) continue;
                        string loc = (GetString(p, "location") ?? defaults.Location).Trim().TrimStart('+');
                        string fieldLoc = (GetString(p, "fieldLocation") ?? defaults.FieldLocation).Trim().TrimStart('+');
                        IDictionary<string, object> h = GetDict(p, "harness") ?? p;
                        list.Add(new MultiPinHarnessPageSpec
                        {
                            PageNumber = GetInt(p, "pageNumber", 0),
                            Location = loc,
                            Title = GetString(p, "title") ?? "多芯插接件与预制线束",
                            Harness = ParseHarnessConfig(h, plant, loc, fieldLoc, defaults)
                        });
                    }
                }
                batch.Pages = list.ToArray();
                return batch;
            }

            private static MultiPinHarnessConfig ParseHarnessConfig(
                IDictionary<string, object> h,
                string plant,
                string loc,
                string fieldLoc,
                ProjectDefaults defaults)
            {
                var cfg = new MultiPinHarnessConfig
                {
                    BottomLeft = GetPoint(h, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(h, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(h, "gridMm", defaults.GridMm),
                    SourceDeviceTag = QualifyTag(GetString(h, "sourceDeviceTag"), plant, loc),
                    SourceDevicePart = GetString(h, "sourceDevicePart"),
                    SourceDeviceDescription = GetString(h, "sourceDeviceDescription"),
                    SourceConnectorTag = QualifyTag(GetString(h, "sourceConnectorTag"), plant, loc),
                    SourceConnectorPart = GetString(h, "sourceConnectorPart"),
                    TargetDeviceTag = QualifyTag(GetString(h, "targetDeviceTag"), plant, fieldLoc),
                    TargetDevicePart = GetString(h, "targetDevicePart"),
                    TargetDeviceDescription = GetString(h, "targetDeviceDescription"),
                    TargetConnectorTag = QualifyTag(GetString(h, "targetConnectorTag"), plant, fieldLoc),
                    TargetConnectorPart = GetString(h, "targetConnectorPart"),
                    CableTag = QualifyTag(GetString(h, "cableTag"), plant, loc),
                    CableType = GetString(h, "cableType"),
                    CableLength = GetString(h, "cableLength"),
                    CablePartNumber = GetString(h, "cablePartNumber"),
                    CableDescription = GetString(h, "cableDescription"),
                    WireCount = GetInt(h, "wireCount", 0),
                    CoreMap = defaults.CoreMap,
                    IncludeShield = GetBool(h, "includeShield", false),
                    ShieldEarthNet = GetString(h, "shieldEarthNet") ?? "PE",
                    UseCoreIdInDesignation = GetBool(h, "useCoreIdInDesignation", false),
                    PinEvidence = GetString(h, "pinEvidence")
                };

                IList strands = GetList(h, "strands");
                var list = new List<HarnessStrandSpec>();
                if (strands != null)
                {
                    for (int i = 0; i < strands.Count; i++)
                    {
                        var s = strands[i] as IDictionary<string, object>;
                        if (s == null) continue;
                        list.Add(new HarnessStrandSpec
                        {
                            SourcePin = GetString(s, "sourcePin"),
                            TargetPin = GetString(s, "targetPin"),
                            SignalName = GetString(s, "signalName"),
                            CoreId = GetString(s, "coreId"),
                            CoreColor = GetString(s, "coreColor"),
                            WireCrossSection = GetString(s, "wireCrossSection"),
                            IsShield = GetBool(s, "isShield", false),
                            IsProtectiveEarth = GetBool(s, "isProtectiveEarth", false)
                        });
                    }
                }
                cfg.Strands = list.ToArray();
                return cfg;
            }

            private static PlcRackHardwareConfig ParsePlcRackConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                var cfg = new PlcRackHardwareConfig
                {
                    Plant = plant,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageNumber = GetInt(d, "startPageNumber", 100),
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    MaxSlotsPerPage = GetInt(d, "maxSlotsPerPage", 10),
                    PageType = ParseEnum(GetString(d, "pageType"), DocumentType.Overview)
                };

                IList stations = GetList(d, "stations");
                var stList = new List<PlcRackStationSpec>();
                if (stations != null)
                {
                    for (int i = 0; i < stations.Count; i++)
                    {
                        var s = stations[i] as IDictionary<string, object>;
                        if (s == null) continue;
                        string loc = (GetString(s, "location") ?? defaults.Location).Trim().TrimStart('+');
                        int pageNum;
                        var st = new PlcRackStationSpec
                        {
                            StationName = GetString(s, "stationName"),
                            Location = loc,
                            IpAddress = GetString(s, "ipAddress"),
                            RackTitle = GetString(s, "rackTitle"),
                            PageNumber = TryGetInt(s, "pageNumber", out pageNum) ? (int?)pageNum : null,
                            IncludeExpansionReserveSlot = GetBool(s, "includeExpansionReserveSlot", true),
                            ExpansionNote = GetString(s, "expansionNote") ?? "I/O 扩展预留槽位"
                        };

                        IList slots = GetList(s, "slots");
                        var slotList = new List<RackSlotSpec>();
                        if (slots != null)
                        {
                            for (int j = 0; j < slots.Count; j++)
                            {
                                var sl = slots[j] as IDictionary<string, object>;
                                if (sl == null) continue;
                                slotList.Add(new RackSlotSpec
                                {
                                    SlotNumber = GetInt(sl, "slotNumber", j + 1),
                                    ModuleTag = QualifyTag(GetString(sl, "moduleTag"), plant, loc),
                                    ModuleType = GetString(sl, "moduleType"),
                                    PartNumber = GetString(sl, "partNumber"),
                                    ArticleVariant = GetString(sl, "articleVariant") ?? "1",
                                    Description = GetString(sl, "description"),
                                    AddressRange = GetString(sl, "addressRange"),
                                    BaseUnitKind = ParseEnum(GetString(sl, "baseUnitKind"), RackBaseUnitKind.None),
                                    BaseUnitPart = GetString(sl, "baseUnitPart"),
                                    WidthWeight = GetPositiveDouble(sl, "widthWeight", 1.0),
                                    SupplyNet = GetString(sl, "supplyNet"),
                                    ZeroNet = GetString(sl, "zeroNet"),
                                    IsSpare = GetBool(sl, "isSpare", false),
                                    IsMainFunction = GetBool(sl, "isMainFunction", false)
                                });
                            }
                        }
                        st.Slots = slotList.ToArray();
                        stList.Add(st);
                    }
                }
                cfg.Stations = stList.ToArray();
                return cfg;
            }

            private static MultiCabinetNetworkConfig ParseMultiCabinetNetworkConfig(
                Project project,
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                var cfg = new MultiCabinetNetworkConfig
                {
                    Plant = plant,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageNumber = GetInt(d, "startPageNumber", 105),
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    CoreMap = defaults.CoreMap
                };

                IList cabinets = GetList(d, "cabinets");
                var cabList = new List<CabinetSwitchPageSpec>();
                if (cabinets != null)
                {
                    for (int i = 0; i < cabinets.Count; i++)
                    {
                        var c = cabinets[i] as IDictionary<string, object>;
                        if (c == null) continue;
                        string loc = (GetString(c, "location") ?? defaults.Location).Trim().TrimStart('+');
                        int pageNum;
                        IDictionary<string, object> swDict = GetDict(c, "switchConfig") ?? c;
                        cabList.Add(new CabinetSwitchPageSpec
                        {
                            Location = loc,
                            PageNumber = TryGetInt(c, "pageNumber", out pageNum) ? (int?)pageNum : null,
                            Title = GetString(c, "title"),
                            SwitchConfig = ParseSwitchTopologyConfig(project, swDict, plant, loc, defaults)
                        });
                    }
                }
                cfg.Cabinets = cabList.ToArray();

                IList trunks = GetList(d, "trunks");
                var trunkList = new List<CrossCabinetTrunkSpec>();
                if (trunks != null)
                {
                    for (int i = 0; i < trunks.Count; i++)
                    {
                        var t = trunks[i] as IDictionary<string, object>;
                        if (t == null) continue;
                        string srcCab = (GetString(t, "sourceCabinet") ?? defaults.Location).Trim().TrimStart('+');
                        string dstCab = (GetString(t, "targetCabinet") ?? defaults.Location).Trim().TrimStart('+');
                        trunkList.Add(new CrossCabinetTrunkSpec
                        {
                            TrunkNetName = GetString(t, "trunkNetName"),
                            SourceCabinet = srcCab,
                            SourceSwitchTag = QualifyTag(GetString(t, "sourceSwitchTag"), plant, srcCab),
                            SourcePort = GetString(t, "sourcePort"),
                            TargetCabinet = dstCab,
                            TargetSwitchTag = QualifyTag(GetString(t, "targetSwitchTag"), plant, dstCab),
                            TargetPort = GetString(t, "targetPort"),
                            Medium = ParseEnum(GetString(t, "medium"), BackboneMedium.CopperEthernet),
                            CableTag = QualifyTag(GetString(t, "cableTag"), plant, srcCab),
                            CableType = GetString(t, "cableType"),
                            CableLength = GetString(t, "cableLength"),
                            CablePartNumber = GetString(t, "cablePartNumber"),
                            CableArticleVariant = GetString(t, "cableArticleVariant") ?? "1",
                            CableWireCount = GetInt(t, "cableWireCount", 0),
                            CableDescription = GetString(t, "cableDescription"),
                            SourceConverter = ParseFiberConverter(GetDict(t, "sourceConverter"), plant, srcCab),
                            TargetConverter = ParseFiberConverter(GetDict(t, "targetConverter"), plant, dstCab),
                            CoreMap = defaults.CoreMap
                        });
                    }
                }
                cfg.Trunks = trunkList.ToArray();
                return cfg;
            }

            private static FiberConverterSpec ParseFiberConverter(
                IDictionary<string, object> d,
                string plant,
                string loc)
            {
                if (d == null) return null;
                return new FiberConverterSpec
                {
                    DeviceTag = QualifyTag(GetString(d, "deviceTag"), plant, loc),
                    PartNumber = GetString(d, "partNumber"),
                    ArticleVariant = GetString(d, "articleVariant") ?? "1",
                    Description = GetString(d, "description"),
                    SideLabel = GetString(d, "sideLabel"),
                    CopperPort = GetString(d, "copperPort") ?? "RJ45",
                    FiberPort = GetString(d, "fiberPort") ?? "SC",
                    SupplyNet = GetString(d, "supplyNet"),
                    ZeroNet = GetString(d, "zeroNet"),
                    EarthNet = GetString(d, "earthNet")
                };
            }

            private static SwitchTopologyConfig ParseSwitchTopologyConfig(
                Project project,
                IDictionary<string, object> d,
                string plant,
                string loc,
                ProjectDefaults defaults)
            {
                int prefVar;
                PointD bl, tr;
                SwitchPortDistribution dist;
                string distText = GetString(d, "fallbackPortDistribution");

                string switchPartNumber = GetString(d, "switchPartNumber");
                string switchArticleVariant = GetString(d, "switchArticleVariant") ?? "1";
                string fallbackMacroPath = ResolveAssetPath(GetString(d, "fallbackMacroPath"), defaults);
                if (String.IsNullOrWhiteSpace(fallbackMacroPath) && !String.IsNullOrWhiteSpace(switchPartNumber))
                {
                    var articleIndex = BuildProjectArticleIndex(project);
                    string imageRoot = SafeSubstitutePath("$(MD_IMG)");
                    fallbackMacroPath = ResolveHealthyVendorMacroPath(
                        articleIndex, switchPartNumber, switchArticleVariant, 1, false,
                        defaults.MacroDirectory, null, defaults, imageRoot);
                    if (String.IsNullOrWhiteSpace(fallbackMacroPath))
                    {
                        Article hydratedArticle;
                        string key = switchPartNumber.Trim() + "|" +
                            (String.IsNullOrWhiteSpace(switchArticleVariant) ? "1" : switchArticleVariant.Trim());
                        if (articleIndex.TryGetValue(key, out hydratedArticle) && hydratedArticle != null)
                        {
                            string artMacro = SafeArticlePropString(hydratedArticle.Properties.ARTICLE_MACRO);
                            if (!String.IsNullOrWhiteSpace(artMacro))
                            {
                                string candidate = ResolveMacroCandidatePath(artMacro, defaults);
                                if (IsHealthyVendorMacroFile(candidate, 1, imageRoot))
                                    fallbackMacroPath = candidate;
                                else if (artMacro.StartsWith("$(", StringComparison.Ordinal) &&
                                    artMacro.EndsWith(".ema", StringComparison.OrdinalIgnoreCase))
                                    fallbackMacroPath = artMacro;
                            }
                        }
                    }
                }

                var cfg = new SwitchTopologyConfig
                {
                    SwitchTag = QualifyTag(GetString(d, "switchTag"), plant, loc),
                    SwitchDescription = GetString(d, "switchDescription") ?? "工业以太网交换机",
                    SwitchModelCaption = GetString(d, "switchModelCaption"),
                    SwitchPartNumber = switchPartNumber,
                    SwitchArticleVariant = switchArticleVariant,
                    PreferredMacroVariant = TryGetInt(d, "preferredMacroVariant", out prefVar) ? (int?)prefVar : null,
                    MacroDirectory = ResolveRelativePath(GetString(d, "macroDirectory"), defaults.BaseDirectory) ?? defaults.MacroDirectory,
                    PowerStripLabel = GetString(d, "powerStripLabel"),
                    FallbackMacroPath = fallbackMacroPath,
                    FallbackAnchorsJsonPath = ResolveAssetPath(GetString(d, "fallbackAnchorsJsonPath"), defaults),
                    AreaBottomLeft = TryGetPoint(d, "areaBottomLeft", out bl) ? (PointD?)bl : null,
                    AreaTopRight = TryGetPoint(d, "areaTopRight", out tr) ? (PointD?)tr : null,
                    GridMm = GetDouble(d, "gridMm", 0.0),
                    CoreMap = defaults.CoreMap,
                    FallbackPortDistribution = (distText != null && TryParseEnum<SwitchPortDistribution>(distText, out dist))
                        ? (SwitchPortDistribution?)dist : null,
                    FallbackPowerDirection = ParseEnum(GetString(d, "fallbackPowerDirection"), PinBase.Directions.Down),
                    AllowProceduralFallback = defaults.AllowProceduralFallback || GetBool(d, "allowProceduralFallback", false)
                };
                cfg.UseR05CardStyle = GetBool(d, "useR05CardStyle", cfg.UseR05CardStyle);

                IList feeds = GetList(d, "powerFeeds");
                if (feeds != null)
                {
                    for (int i = 0; i < feeds.Count; i++)
                    {
                        var f = feeds[i] as IDictionary<string, object>;
                        if (f == null) continue;
                        cfg.PowerFeeds.Add(new SwitchPowerFeedSpec
                        {
                            PinName = GetString(f, "pinName"),
                            RoleLabel = GetString(f, "roleLabel"),
                            NetName = GetString(f, "netName"),
                            IsStarSource = GetBool(f, "isStarSource", false)
                        });
                    }
                }

                IList links = GetList(d, "links");
                if (links != null)
                {
                    for (int i = 0; i < links.Count; i++)
                    {
                        var l = links[i] as IDictionary<string, object>;
                        if (l == null) continue;
                        PointD ovPt;
                        string ovPageRef = GetString(l, "overviewPage");
                        cfg.Links.Add(new SwitchStationLinkSpec
                        {
                            SwitchPort = GetString(l, "switchPort"),
                            PeerTag = QualifyTag(GetString(l, "peerTag"), plant, loc),
                            PeerDescription = GetString(l, "peerDescription"),
                            PeerPartNumber = GetString(l, "peerPartNumber"),
                            PeerArticleVariant = GetString(l, "peerArticleVariant") ?? "1",
                            PeerPort = GetString(l, "peerPort"),
                            IpAddress = GetString(l, "ipAddress"),
                            PeerNote = GetString(l, "peerNote"),
                            CableTag = QualifyTag(GetString(l, "cableTag"), plant, loc),
                            CableType = GetString(l, "cableType") ?? "IE TP Cat 6A",
                            CableLength = GetString(l, "cableLength") ?? "3",
                            CableWireCount = GetInt(l, "cableWireCount", 8),
                            CableDescription = GetString(l, "cableDescription") ?? "PROFINET",
                            CableCoreId = GetString(l, "cableCoreId") ?? "ETH",
                            CablePartNumber = GetString(l, "cablePartNumber"),
                            CableArticleVariant = GetString(l, "cableArticleVariant") ?? "1",
                            OverviewPage = !String.IsNullOrWhiteSpace(ovPageRef) ? FindProjectPage(project, ovPageRef) : null,
                            OverviewPoint = TryGetPoint(l, "overviewPoint", out ovPt) ? (PointD?)ovPt : null,
                            IsPeerMainFunction = GetBool(l, "isPeerMainFunction", false)
                        });
                    }
                }

                return cfg;
            }

            private static PlcStationConfig ParsePlcStationConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults,
                int defaultStartPage)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                string loc = (GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+');
                string fieldLoc = (GetString(d, "fieldLocation") ?? defaults.FieldLocation).Trim().TrimStart('+');

                var cfg = new PlcStationConfig
                {
                    Plant = plant,
                    Location = loc,
                    FieldLocation = fieldLoc,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageNumber = GetInt(d, "startPageNumber", defaultStartPage),
                    PageTitlePrefix = GetString(d, "pageTitlePrefix") ?? "PLC I/O",
                    PlcTag = QualifyTag(GetString(d, "plcTag"), plant, loc),
                    PlcDescription = GetString(d, "plcDescription"),
                    PlcPartNumber = GetString(d, "plcPartNumber"),
                    PlcArticleVariant = GetString(d, "plcArticleVariant") ?? "1",
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc),
                    StripDescription = GetString(d, "stripDescription"),
                    TerminalPartNumber = GetString(d, "terminalPartNumber"),
                    CableTagPrefix = QualifyTag(GetString(d, "cableTagPrefix"), plant, loc),
                    CableType = GetString(d, "cableType"),
                    CableLength = GetString(d, "cableLength"),
                    CablePartNumber = GetString(d, "cablePartNumber"),
                    CoreMap = defaults.CoreMap,
                    MaxChannelsPerSide = GetInt(d, "maxChannelsPerSide", 8),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    AreaLeft = GetDouble(d, "areaLeft", 40.0),
                    AreaRight = GetDouble(d, "areaRight", 400.0),
                    AreaBottom = GetDouble(d, "areaBottom", 44.0),
                    AreaTop = GetDouble(d, "areaTop", 276.0),
                    MinColumnPitchMm = GetPositiveDouble(d, "minColumnPitchMm", 20.0),
                    MaxColumnPitchMm = GetPositiveDouble(d, "maxColumnPitchMm", 40.0),
                    PowerPinPitchMm = GetPositiveDouble(d, "powerPinPitchMm", 16.0),
                    BoxBottomY = GetDouble(d, "boxBottomY", 132.0),
                    BoxTopY = GetDouble(d, "boxTopY", 168.0),
                    RepeatPowerPinsOnAllPages = GetBool(d, "repeatPowerPinsOnAllPages", false)
                };
                cfg.PlacePowerPinsOnRight = GetBool(d, "placePowerPinsOnRight", cfg.PlacePowerPinsOnRight);
                cfg.AllowMixedIoOverride = GetBool(d, "allowMixedIoOverride", false);
                IList allowedRolesRaw = GetList(d, "allowedRoles");
                if (allowedRolesRaw != null && allowedRolesRaw.Count > 0)
                {
                    var roleList = new List<PlcChannelRole>();
                    for (int r = 0; r < allowedRolesRaw.Count; r++)
                    {
                        string roleStr = allowedRolesRaw[r] as string;
                        PlcChannelRole parsedRole;
                        if (TryParseEnum<PlcChannelRole>(roleStr, out parsedRole))
                            roleList.Add(parsedRole);
                    }
                    if (roleList.Count > 0)
                        cfg.AllowedRoles = roleList.ToArray();
                }
                string upperZoneCaption = GetString(d, "upperZoneCaption");
                if (upperZoneCaption != null) cfg.UpperZoneCaption = upperZoneCaption;
                string lowerZoneCaption = GetString(d, "lowerZoneCaption");
                if (lowerZoneCaption != null) cfg.LowerZoneCaption = lowerZoneCaption;

                IList pwr = GetList(d, "powerPins");
                var pwrList = new List<PlcPowerPinSpec>();
                if (pwr != null)
                {
                    for (int i = 0; i < pwr.Count; i++)
                    {
                        var p = pwr[i] as IDictionary<string, object>;
                        if (p == null) continue;
                        pwrList.Add(new PlcPowerPinSpec
                        {
                            Plug = GetString(p, "plug"),
                            Pin = GetString(p, "pin"),
                            Label = GetString(p, "label"),
                            NetName = GetString(p, "netName"),
                            UpperSide = GetBool(p, "upperSide", false),
                            Group = (short)GetInt(p, "group", 2),
                            Kind = (short)GetInt(p, "kind", 5)
                        });
                    }
                }
                cfg.PowerPins = pwrList.ToArray();

                IList chs = GetList(d, "channels");
                var chList = new List<PlcChannelSpec>();
                if (chs != null)
                {
                    for (int i = 0; i < chs.Count; i++)
                    {
                        var c = chs[i] as IDictionary<string, object>;
                        if (c == null) continue;
                        PlcFieldDeviceKind fk = ParseEnum(GetString(c, "fieldKind"), PlcFieldDeviceKind.CrossPageOnly);
                        string defaultDevLoc = (fk == PlcFieldDeviceKind.RelayCoil) ? loc : fieldLoc;
                        AnalogSignalKind ak;
                        string akText = GetString(c, "analogKind");
                        chList.Add(new PlcChannelSpec
                        {
                            Role = ParseEnum(GetString(c, "role"), PlcChannelRole.DigitalInput),
                            Plug = GetString(c, "plug"),
                            Pin = GetString(c, "pin"),
                            Address = GetString(c, "address"),
                            Description = GetString(c, "description"),
                            FieldKind = fk,
                            FieldDeviceTag = QualifyTag(GetString(c, "fieldDeviceTag"), plant, defaultDevLoc),
                            FieldPartNumber = GetString(c, "fieldPartNumber"),
                            FieldPins = GetStringArray(c, "fieldPins"),
                            TerminalNumber = GetString(c, "terminalNumber"),
                            WireNumber = GetString(c, "wireNumber"),
                            CommonNet = GetString(c, "commonNet"),
                            OutputContactPageNet = GetString(c, "outputContactPageNet"),
                            RelayContactTargetNet = GetString(c, "relayContactTargetNet"),
                            AnalogKind = (akText != null && TryParseEnum<AnalogSignalKind>(akText, out ak))
                                ? (AnalogSignalKind?)ak : null,
                            CableGroup = GetString(c, "cableGroup"),
                            FieldBoxCaption = GetString(c, "fieldBoxCaption"),
                            SecondPin = GetString(c, "secondPin"),
                            ThirdPin = GetString(c, "thirdPin"),
                            ExtraTerminalNumbers = GetStringArray(c, "extraTerminalNumbers"),
                            ShieldTerminal = GetString(c, "shieldTerminal"),
                            ShieldEarthNet = GetString(c, "shieldEarthNet"),
                            SensorPositiveNet = GetString(c, "sensorPositiveNet"),
                            SensorZeroNet = GetString(c, "sensorZeroNet"),
                            RelayContactPins = GetStringArray(c, "relayContactPins"),
                            FieldPartVariant = GetString(c, "fieldPartVariant") ?? "1"
                        });
                    }
                }
                cfg.Channels = chList.ToArray();
                return cfg;
            }

            private static AnalogChannelConfig ParseAnalogChannelConfig(
                IDictionary<string, object> d,
                PlcStationConfig station,
                int index,
                ProjectDefaults defaults)
            {
                string plant = station.Plant;
                string loc = station.Location;
                string fieldLoc = station.FieldLocation;
                PointD defaultOrigin = new PointD(80.0 + index * 72.0, 120.0);

                var cfg = new AnalogChannelConfig
                {
                    Origin = GetPoint(d, "origin", defaultOrigin),
                    DeviceTag = QualifyTag(GetString(d, "deviceTag"), plant, fieldLoc),
                    Description = GetString(d, "description"),
                    PartNumber = GetString(d, "partNumber"),
                    SignalKind = ParseEnum(GetString(d, "signalKind"), AnalogSignalKind.TwoWire4To20mA),
                    PlcTag = QualifyTag(GetString(d, "plcTag"), plant, loc) ?? station.PlcTag,
                    PlcPlug = GetString(d, "plcPlug"),
                    PlcPositivePin = GetString(d, "plcPositivePin"),
                    PlcNegativePin = GetString(d, "plcNegativePin"),
                    PlcThirdPin = GetString(d, "plcThirdPin"),
                    Address = GetString(d, "address"),
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc) ?? station.StripTag,
                    TerminalNumbers = GetStringArray(d, "terminalNumbers"),
                    ShieldTerminal = GetString(d, "shieldTerminal"),
                    SupplyNet = GetString(d, "supplyNet"),
                    ReturnNet = GetString(d, "returnNet"),
                    FieldLocation = GetString(d, "fieldLocation") ?? fieldLoc,
                    DevicePins = GetStringArray(d, "devicePins"),
                    ShieldEarthNet = GetString(d, "shieldEarthNet") ?? "PE",
                    UseCrossPageInterruptions = GetBool(d, "useCrossPageInterruptions", false),
                    PositiveSignalNet = GetString(d, "positiveSignalNet"),
                    NegativeSignalNet = GetString(d, "negativeSignalNet"),
                    ThirdSignalNet = GetString(d, "thirdSignalNet"),
                    DataType = GetString(d, "dataType") ?? "INT",
                    ArticleVariant = GetString(d, "articleVariant") ?? "1",
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    LanePitchMm = GetPositiveDouble(d, "lanePitchMm", 12.0)
                };

                IDictionary<string, object> cable = GetDict(d, "cable");
                if (cable != null)
                    cfg.Cable = ParseFieldCableConfig(cable, plant, loc, defaults);
                return cfg;
            }

            private static FieldCableConfig ParseFieldCableConfig(
                IDictionary<string, object> c,
                string plant,
                string loc,
                ProjectDefaults defaults)
            {
                if (c == null) return null;
                double len;
                return new FieldCableConfig
                {
                    Tag = QualifyTag(GetString(c, "tag"), plant, loc),
                    Type = GetString(c, "type"),
                    PartNumber = GetString(c, "partNumber"),
                    LengthMeters = TryGetDouble(c, "lengthMeters", out len) && len > 0.0 ? (double?)len : null,
                    WireCount = GetInt(c, "wireCount", 2),
                    CoreIds = GetStringArray(c, "coreIds"),
                    CoreMap = defaults.CoreMap
                };
            }

            private static FieldMechanismBatchConfig ParseFieldMechanismBatchConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                string loc = (GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+');
                string fieldLoc = (GetString(d, "fieldLocation") ?? defaults.FieldLocation).Trim().TrimStart('+');

                var cfg = new FieldMechanismBatchConfig
                {
                    Plant = plant,
                    Location = loc,
                    FieldLocation = fieldLoc,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageNumber = GetInt(d, "startPageNumber", 200),
                    PageStep = GetInt(d, "pageStep", 1),
                    PageTitlePrefix = GetString(d, "pageTitlePrefix") ?? "现场机构与检测回路",
                    StripTagPrefix = QualifyTag(GetString(d, "stripTagPrefix"), plant, loc),
                    FeedTerminalPart = GetString(d, "feedTerminalPart"),
                    NeutralTerminalPart = GetString(d, "neutralTerminalPart"),
                    EarthTerminalPart = GetString(d, "earthTerminalPart"),
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    MaxColumnsPerPage = GetInt(d, "maxColumnsPerPage", 4),
                    NoteLines = GetStringArray(d, "noteLines"),
                    CoreMap = defaults.CoreMap
                };

                IList entries = GetList(d, "entries");
                var list = new List<FieldMechanismEntry>();
                if (entries != null)
                {
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var e = entries[i] as IDictionary<string, object>;
                        if (e == null) continue;
                        FieldMechanismKind kind = ParseEnum(GetString(e, "kind"), FieldMechanismKind.DoubleCoilCylinder);
                        var item = new FieldMechanismEntry
                        {
                            Kind = kind,
                            Label = GetString(e, "label")
                        };
                        switch (kind)
                        {
                            case FieldMechanismKind.DoubleCoilCylinder:
                                item.DoubleCoilCylinder = ParseDoubleCoilCylinder(GetDict(e, "doubleCoilCylinder") ?? e, plant, loc, fieldLoc);
                                break;
                            case FieldMechanismKind.SingleCoilValve:
                                item.SingleCoilValve = ParseSingleCoilValveMechanism(GetDict(e, "singleCoilValve") ?? e, plant, loc, fieldLoc, defaults);
                                break;
                            case FieldMechanismKind.SensorCluster:
                                item.SensorCluster = ParseSensorCluster(GetDict(e, "sensorCluster") ?? e, plant, loc, fieldLoc);
                                break;
                            case FieldMechanismKind.HeaterZone:
                                item.HeaterZone = ParseHeaterZone(GetDict(e, "heaterZone") ?? e, plant, loc, fieldLoc);
                                break;
                        }
                        list.Add(item);
                    }
                }
                cfg.Entries = list.ToArray();
                return cfg;
            }

            private static DoubleCoilCylinderConfig ParseDoubleCoilCylinder(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc)
            {
                return new DoubleCoilCylinderConfig
                {
                    StationName = GetString(d, "stationName"),
                    ValveTag = QualifyTag(GetString(d, "valveTag"), plant, fieldLoc),
                    ValvePartNumber = GetString(d, "valvePartNumber"),
                    ValveDescription = GetString(d, "valveDescription"),
                    ExtendCoilLabel = GetString(d, "extendCoilLabel") ?? "动点/伸出",
                    RetractCoilLabel = GetString(d, "retractCoilLabel") ?? "原点/缩回",
                    ExtendDoNet = GetString(d, "extendDoNet"),
                    RetractDoNet = GetString(d, "retractDoNet"),
                    CommonNet = GetString(d, "commonNet"),
                    OutputSide = ParseEnum(GetString(d, "outputSide"), FieldOutputSide.HighSide),
                    ExtendCoilPins = GetStringArray(d, "extendCoilPins") ?? new[] { "A1", "A2" },
                    RetractCoilPins = GetStringArray(d, "retractCoilPins") ?? new[] { "B1", "B2" },
                    ExtendTerminals = GetStringArray(d, "extendTerminals"),
                    RetractTerminals = GetStringArray(d, "retractTerminals"),
                    CableTag = QualifyTag(GetString(d, "cableTag"), plant, loc),
                    CableType = GetString(d, "cableType"),
                    CableLength = GetString(d, "cableLength"),
                    CablePartNumber = GetString(d, "cablePartNumber"),
                    ValveCores = GetStringArray(d, "valveCores"),
                    ExtendSensorTag = QualifyTag(GetString(d, "extendSensorTag"), plant, fieldLoc),
                    ExtendSensorPart = GetString(d, "extendSensorPart"),
                    ExtendSensorDiNet = GetString(d, "extendSensorDiNet"),
                    ExtendSensorPins = GetStringArray(d, "extendSensorPins") ?? new[] { "1", "4", "3" },
                    ExtendSensorTerminals = GetStringArray(d, "extendSensorTerminals"),
                    RetractSensorTag = QualifyTag(GetString(d, "retractSensorTag"), plant, fieldLoc),
                    RetractSensorPart = GetString(d, "retractSensorPart"),
                    RetractSensorDiNet = GetString(d, "retractSensorDiNet"),
                    RetractSensorPins = GetStringArray(d, "retractSensorPins") ?? new[] { "1", "4", "3" },
                    RetractSensorTerminals = GetStringArray(d, "retractSensorTerminals"),
                    SensorOutput = ParseEnum(GetString(d, "sensorOutput"), SensorOutput.Pnp),
                    SensorPositiveNet = GetString(d, "sensorPositiveNet"),
                    SensorZeroNet = GetString(d, "sensorZeroNet"),
                    SensorCableTag = QualifyTag(GetString(d, "sensorCableTag"), plant, loc),
                    SensorCableType = GetString(d, "sensorCableType"),
                    SensorCableLength = GetString(d, "sensorCableLength"),
                    SensorCablePart = GetString(d, "sensorCablePart"),
                    SensorCableCores = GetStringArray(d, "sensorCableCores"),
                    SensorNativePinIndices = GetIntArray(d, "sensorNativePinIndices") ?? new[] { 0, 1, 2 },
                    SensorMagnetic = GetBool(d, "sensorMagnetic", true),
                    SensorVariant = GetInt(d, "sensorVariant", 6),
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc),
                    PinEvidence = GetString(d, "pinEvidence")
                };
            }

            private static SingleCoilValveMechanismConfig ParseSingleCoilValveMechanism(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc,
                ProjectDefaults defaults)
            {
                var cfg = new SingleCoilValveMechanismConfig
                {
                    StationName = GetString(d, "stationName"),
                    PinEvidence = GetString(d, "pinEvidence")
                };

                IDictionary<string, object> v = GetDict(d, "valve");
                if (v != null)
                {
                    var valve = new ValveDoLoopConfig
                    {
                        Origin = GetPoint(v, "origin", new PointD(0.0, 0.0)),
                        DeviceTag = QualifyTag(GetString(v, "deviceTag"), plant, fieldLoc),
                        Description = GetString(v, "description"),
                        PartNumber = GetString(v, "partNumber"),
                        StripTag = QualifyTag(GetString(v, "stripTag"), plant, loc),
                        DevicePins = GetStringArray(v, "devicePins") ?? new[] { "1", "2" },
                        TerminalNumbers = GetStringArray(v, "terminalNumbers"),
                        Cable = ParseFieldCableConfig(GetDict(v, "cable"), plant, loc, defaults),
                        OutputSide = ParseEnum(GetString(v, "outputSide"), FieldOutputSide.HighSide),
                        DoNet = GetString(v, "doNet"),
                        CommonNet = GetString(v, "commonNet")
                    };
                    IDictionary<string, object> relay = GetDict(v, "relay");
                    if (relay != null)
                    {
                        valve.Relay = new ValveRelayConfig
                        {
                            Tag = QualifyTag(GetString(relay, "tag"), plant, loc),
                            PartNumber = GetString(relay, "partNumber"),
                            CoilCommonNet = GetString(relay, "coilCommonNet"),
                            ValveFeedNet = GetString(relay, "valveFeedNet"),
                            CoilPins = GetStringArray(relay, "coilPins") ?? new[] { "A1", "A2" },
                            ContactPins = GetStringArray(relay, "contactPins") ?? new[] { "13", "14" },
                            NormallyClosed = GetBool(relay, "normallyClosed", false)
                        };
                    }
                    cfg.Valve = valve;
                }

                IList sensors = GetList(d, "feedbackSensors");
                if (sensors != null)
                {
                    var sList = new List<SensorFeedbackEntry>();
                    for (int i = 0; i < sensors.Count; i++)
                    {
                        var s = sensors[i] as IDictionary<string, object>;
                        if (s == null) continue;
                        sList.Add(new SensorFeedbackEntry
                        {
                            DeviceTag = QualifyTag(GetString(s, "deviceTag"), plant, fieldLoc),
                            Description = GetString(s, "description"),
                            PartNumber = GetString(s, "partNumber"),
                            Output = ParseEnum(GetString(s, "output"), SensorOutput.Pnp),
                            Magnetic = GetBool(s, "magnetic", true),
                            NormallyClosed = GetBool(s, "normallyClosed", false),
                            Variant = GetInt(s, "variant", 6),
                            DevicePins = GetStringArray(s, "devicePins") ?? new[] { "1", "4", "3" },
                            NativePinIndices = GetIntArray(s, "nativePinIndices") ?? new[] { 0, 1, 2 },
                            TerminalNumbers = GetStringArray(s, "terminalNumbers"),
                            PositiveNet = GetString(s, "positiveNet"),
                            DiNet = GetString(s, "diNet"),
                            ZeroNet = GetString(s, "zeroNet"),
                            CableTag = QualifyTag(GetString(s, "cableTag"), plant, loc),
                            CableType = GetString(s, "cableType"),
                            CableLength = GetString(s, "cableLength"),
                            CablePartNumber = GetString(s, "cablePartNumber"),
                            CableCores = GetStringArray(s, "cableCores"),
                            PinEvidence = GetString(s, "pinEvidence")
                        });
                    }
                    cfg.FeedbackSensors = sList.ToArray();
                }

                return cfg;
            }

            private static SensorClusterConfig ParseSensorCluster(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc)
            {
                var cfg = new SensorClusterConfig
                {
                    ClusterName = GetString(d, "clusterName"),
                    PositiveNet = GetString(d, "positiveNet"),
                    ZeroNet = GetString(d, "zeroNet"),
                    CableTag = QualifyTag(GetString(d, "cableTag"), plant, loc),
                    CableType = GetString(d, "cableType"),
                    CableLength = GetString(d, "cableLength"),
                    CablePartNumber = GetString(d, "cablePartNumber"),
                    CableCores = GetStringArray(d, "cableCores"),
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc)
                };

                IList items = GetList(d, "sensors");
                var list = new List<SensorClusterItem>();
                if (items != null)
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        var s = items[i] as IDictionary<string, object>;
                        if (s == null) continue;
                        list.Add(new SensorClusterItem
                        {
                            DeviceTag = QualifyTag(GetString(s, "deviceTag"), plant, fieldLoc),
                            Description = GetString(s, "description"),
                            PartNumber = GetString(s, "partNumber"),
                            Output = ParseEnum(GetString(s, "output"), SensorOutput.Pnp),
                            Magnetic = GetBool(s, "magnetic", false),
                            NormallyClosed = GetBool(s, "normallyClosed", false),
                            Variant = GetInt(s, "variant", 6),
                            DevicePins = GetStringArray(s, "devicePins") ?? new[] { "1", "4", "3" },
                            NativePinIndices = GetIntArray(s, "nativePinIndices") ?? new[] { 0, 1, 2 },
                            TerminalNumbers = GetStringArray(s, "terminalNumbers"),
                            DiNet = GetString(s, "diNet"),
                            PinEvidence = GetString(s, "pinEvidence")
                        });
                    }
                }
                cfg.Sensors = list.ToArray();
                return cfg;
            }

            private static HeaterZoneConfig ParseHeaterZone(
                IDictionary<string, object> d,
                string plant,
                string loc,
                string fieldLoc)
            {
                return new HeaterZoneConfig
                {
                    ZoneName = GetString(d, "zoneName"),
                    BreakerTag = QualifyTag(GetString(d, "breakerTag"), plant, loc),
                    BreakerPart = GetString(d, "breakerPart"),
                    BreakerPoles = GetInt(d, "breakerPoles", 1),
                    BreakerPins = GetStringArray(d, "breakerPins"),
                    AcFeedNets = GetStringArray(d, "acFeedNets"),
                    EarthNet = GetString(d, "earthNet") ?? "PE",
                    SsrTag = QualifyTag(GetString(d, "ssrTag"), plant, loc),
                    SsrPart = GetString(d, "ssrPart"),
                    SsrDescription = GetString(d, "ssrDescription") ?? "固态继电器 SSR",
                    SsrLoadPins = GetStringArray(d, "ssrLoadPins") ?? new[] { "1", "2" },
                    SsrControlPins = GetStringArray(d, "ssrControlPins") ?? new[] { "3+", "4-" },
                    ControlDoNet = GetString(d, "controlDoNet"),
                    ControlReturnNet = GetString(d, "controlReturnNet"),
                    HeaterTag = QualifyTag(GetString(d, "heaterTag"), plant, fieldLoc),
                    HeaterPart = GetString(d, "heaterPart"),
                    HeaterDescription = GetString(d, "heaterDescription") ?? "加热器",
                    HeaterPins = GetStringArray(d, "heaterPins") ?? new[] { "1", "2", "PE" },
                    Terminals = GetStringArray(d, "terminals"),
                    CableTag = QualifyTag(GetString(d, "cableTag"), plant, loc),
                    CableType = GetString(d, "cableType"),
                    CableLength = GetString(d, "cableLength"),
                    CablePartNumber = GetString(d, "cablePartNumber"),
                    CableCores = GetStringArray(d, "cableCores"),
                    TempSensorTag = QualifyTag(GetString(d, "tempSensorTag"), plant, fieldLoc),
                    TempSensorPart = GetString(d, "tempSensorPart"),
                    TempSensorDescription = GetString(d, "tempSensorDescription"),
                    TempSensorKind = GetString(d, "tempSensorKind"),
                    TempSensorPins = GetStringArray(d, "tempSensorPins"),
                    TempTerminals = GetStringArray(d, "tempTerminals"),
                    TempSignalNets = GetStringArray(d, "tempSignalNets"),
                    TempCableTag = QualifyTag(GetString(d, "tempCableTag"), plant, loc),
                    TempCableType = GetString(d, "tempCableType"),
                    TempCableLength = GetString(d, "tempCableLength"),
                    TempCablePart = GetString(d, "tempCablePart"),
                    TempCableCores = GetStringArray(d, "tempCableCores"),
                    TempShieldTerminal = GetString(d, "tempShieldTerminal"),
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, loc),
                    PinEvidence = GetString(d, "pinEvidence")
                };
            }

            private static SafetySystemConfig ParseSafetyConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                string loc = (GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+');
                string fieldLoc = (GetString(d, "fieldLocation") ?? defaults.FieldLocation).Trim().TrimStart('+');

                var cfg = new SafetySystemConfig
                {
                    Plant = plant,
                    Location = loc,
                    FieldLocation = fieldLoc,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageNumber = GetInt(d, "startPageNumber", 600),
                    PageTitlePrefix = GetString(d, "pageTitlePrefix") ?? "安全回路与安全矩阵",
                    ControllerKind = ParseEnum(GetString(d, "controllerKind"), SafetyControllerKind.SafetyRelay),
                    ControllerTag = QualifyTag(GetString(d, "controllerTag"), plant, loc),
                    ControllerPartNumber = GetString(d, "controllerPartNumber"),
                    ControllerDescription = GetString(d, "controllerDescription"),
                    SupplyNet = GetString(d, "supplyNet"),
                    ZeroNet = GetString(d, "zeroNet"),
                    SupplyPins = GetStringArray(d, "supplyPins") ?? new[] { "A1", "A2" },
                    StripTagPrefix = QualifyTag(GetString(d, "stripTagPrefix"), plant, loc),
                    FeedTerminalPart = GetString(d, "feedTerminalPart"),
                    EarthTerminalPart = GetString(d, "earthTerminalPart"),
                    ResetButtonTag = QualifyTag(GetString(d, "resetButtonTag"), plant, fieldLoc),
                    ResetButtonPart = GetString(d, "resetButtonPart"),
                    ResetButtonPins = GetStringArray(d, "resetButtonPins") ?? new[] { "13", "14" },
                    ResetLoopPins = GetStringArray(d, "resetLoopPins") ?? new[] { "S33", "S34" },
                    AuxMonitorPins = GetStringArray(d, "auxMonitorPins"),
                    AuxMonitorNet = GetString(d, "auxMonitorNet"),
                    BottomLeft = GetPoint(d, "bottomLeft", new PointD(40.0, 44.0)),
                    TopRight = GetPoint(d, "topRight", new PointD(400.0, 276.0)),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    MaxInputStationsPerPage = GetInt(d, "maxInputStationsPerPage", 4),
                    MaxOutputZonesPerPage = GetInt(d, "maxOutputZonesPerPage", 2),
                    CoreMap = defaults.CoreMap,
                    PinEvidence = GetString(d, "pinEvidence"),
                    SafetyCategoryNote = GetString(d, "safetyCategoryNote") ?? "PL d / Cat. 3",
                    ControllerMacroPath = ResolveAssetPath(GetString(d, "controllerMacroPath"), defaults),
                    MacroDirectory = ResolveRelativePath(GetString(d, "macroDirectory"), defaults.BaseDirectory) ?? defaults.MacroDirectory,
                    AllowMacroFallback = GetBool(d, "allowMacroFallback", true),
                    RelayInputPins = GetStringArray(d, "relayInputPins") ?? new[] { "S11", "S12", "S21", "S22" },
                    ChainNetPrefix = GetString(d, "chainNetPrefix"),
                    NoteLines = GetStringArray(d, "noteLines")
                };
                int safetyMacroVar;
                if (TryGetInt(d, "controllerMacroVariant", out safetyMacroVar))
                    cfg.ControllerMacroVariant = safetyMacroVar;
                cfg.UseR05CompactLayout = GetBool(d, "useR05CompactLayout", cfg.UseR05CompactLayout);

                IList estops = GetList(d, "emergencyStops");
                if (estops != null)
                {
                    var list = new List<SafetyEmergencyStopSpec>();
                    for (int i = 0; i < estops.Count; i++)
                    {
                        var e = estops[i] as IDictionary<string, object>;
                        if (e == null) continue;
                        string eLoc = (GetString(e, "location") ?? fieldLoc).Trim().TrimStart('+');
                        list.Add(new SafetyEmergencyStopSpec
                        {
                            DeviceTag = QualifyTag(GetString(e, "deviceTag"), plant, eLoc),
                            Description = GetString(e, "description"),
                            PartNumber = GetString(e, "partNumber"),
                            Location = eLoc,
                            Channel1Pins = GetStringArray(e, "channel1Pins") ?? new[] { "11", "12" },
                            Channel2Pins = GetStringArray(e, "channel2Pins") ?? new[] { "21", "22" },
                            TerminalsCh1 = GetStringArray(e, "terminalsCh1"),
                            TerminalsCh2 = GetStringArray(e, "terminalsCh2"),
                            AuxMonitorPins = GetStringArray(e, "auxMonitorPins"),
                            AuxMonitorDiNet = GetString(e, "auxMonitorDiNet"),
                            AuxMonitorPositiveNet = GetString(e, "auxMonitorPositiveNet"),
                            CableTag = QualifyTag(GetString(e, "cableTag"), plant, loc),
                            CableType = GetString(e, "cableType"),
                            CablePartNumber = GetString(e, "cablePartNumber")
                        });
                    }
                    cfg.EmergencyStops = list.ToArray();
                }

                IList doors = GetList(d, "safetyDoors");
                if (doors != null)
                {
                    var list = new List<SafetyDoorSpec>();
                    for (int i = 0; i < doors.Count; i++)
                    {
                        var dr = doors[i] as IDictionary<string, object>;
                        if (dr == null) continue;
                        string dLoc = (GetString(dr, "location") ?? fieldLoc).Trim().TrimStart('+');
                        list.Add(new SafetyDoorSpec
                        {
                            DeviceTag = QualifyTag(GetString(dr, "deviceTag"), plant, dLoc),
                            Description = GetString(dr, "description"),
                            PartNumber = GetString(dr, "partNumber"),
                            Location = dLoc,
                            Channel1Pins = GetStringArray(dr, "channel1Pins") ?? new[] { "11", "12" },
                            Channel2Pins = GetStringArray(dr, "channel2Pins") ?? new[] { "21", "22" },
                            TerminalsCh1 = GetStringArray(dr, "terminalsCh1"),
                            TerminalsCh2 = GetStringArray(dr, "terminalsCh2"),
                            HasGuardLock = GetBool(dr, "hasGuardLock", false),
                            LockCoilPins = GetStringArray(dr, "lockCoilPins") ?? new[] { "A1", "A2" },
                            LockUnlockDoNet = GetString(dr, "lockUnlockDoNet"),
                            LockCommonNet = GetString(dr, "lockCommonNet"),
                            LockFeedbackPins = GetStringArray(dr, "lockFeedbackPins"),
                            LockFeedbackDiNet = GetString(dr, "lockFeedbackDiNet"),
                            CableTag = QualifyTag(GetString(dr, "cableTag"), plant, loc),
                            CableType = GetString(dr, "cableType"),
                            CablePartNumber = GetString(dr, "cablePartNumber")
                        });
                    }
                    cfg.SafetyDoors = list.ToArray();
                }

                IList curtains = GetList(d, "lightCurtains");
                if (curtains != null)
                {
                    var list = new List<SafetyLightCurtainSpec>();
                    for (int i = 0; i < curtains.Count; i++)
                    {
                        var lc = curtains[i] as IDictionary<string, object>;
                        if (lc == null) continue;
                        string lcLoc = (GetString(lc, "location") ?? fieldLoc).Trim().TrimStart('+');
                        list.Add(new SafetyLightCurtainSpec
                        {
                            EmitterTag = QualifyTag(GetString(lc, "emitterTag"), plant, lcLoc),
                            ReceiverTag = QualifyTag(GetString(lc, "receiverTag"), plant, lcLoc),
                            Description = GetString(lc, "description"),
                            EmitterPartNumber = GetString(lc, "emitterPartNumber"),
                            ReceiverPartNumber = GetString(lc, "receiverPartNumber"),
                            Location = lcLoc,
                            SupplyNet = GetString(lc, "supplyNet"),
                            ZeroNet = GetString(lc, "zeroNet"),
                            EarthNet = GetString(lc, "earthNet"),
                            EmitterSupplyPins = GetStringArray(lc, "emitterSupplyPins") ?? new[] { "1", "3" },
                            ReceiverSupplyPins = GetStringArray(lc, "receiverSupplyPins") ?? new[] { "1", "3" },
                            Ossd1Pin = GetString(lc, "ossd1Pin") ?? "OSSD1",
                            Ossd2Pin = GetString(lc, "ossd2Pin") ?? "OSSD2",
                            Ossd1Net = GetString(lc, "ossd1Net"),
                            Ossd2Net = GetString(lc, "ossd2Net"),
                            PinEvidence = GetString(lc, "pinEvidence"),
                            CableTag = QualifyTag(GetString(lc, "cableTag"), plant, loc),
                            CableType = GetString(lc, "cableType"),
                            CablePartNumber = GetString(lc, "cablePartNumber")
                        });
                    }
                    cfg.LightCurtains = list.ToArray();
                }

                IList edms = GetList(d, "edmContacts");
                if (edms != null)
                {
                    var list = new List<SafetyEdmContactSpec>();
                    for (int i = 0; i < edms.Count; i++)
                    {
                        var edm = edms[i] as IDictionary<string, object>;
                        if (edm == null) continue;
                        list.Add(new SafetyEdmContactSpec
                        {
                            ContactorTag = QualifyTag(GetString(edm, "contactorTag"), plant, loc),
                            Description = GetString(edm, "description"),
                            Pins = GetStringArray(edm, "pins") ?? new[] { "21", "22" }
                        });
                    }
                    cfg.EdmContacts = list.ToArray();
                }

                IList zones = GetList(d, "outputZones");
                if (zones != null)
                {
                    var list = new List<SafetyOutputZoneSpec>();
                    for (int i = 0; i < zones.Count; i++)
                    {
                        var z = zones[i] as IDictionary<string, object>;
                        if (z == null) continue;
                        list.Add(new SafetyOutputZoneSpec
                        {
                            ZoneName = GetString(z, "zoneName"),
                            Channel1OutputPins = GetStringArray(z, "channel1OutputPins") ?? new[] { "13", "14" },
                            Channel2OutputPins = GetStringArray(z, "channel2OutputPins") ?? new[] { "23", "24" },
                            OutputFeed1Net = GetString(z, "outputFeed1Net"),
                            OutputFeed2Net = GetString(z, "outputFeed2Net"),
                            Sto1Net = GetString(z, "sto1Net"),
                            Sto2Net = GetString(z, "sto2Net"),
                            TargetCount = GetInt(z, "targetCount", 1),
                            TargetDescriptions = GetStringArray(z, "targetDescriptions"),
                            Contactor1Tag = QualifyTag(GetString(z, "contactor1Tag"), plant, loc),
                            Contactor1Part = GetString(z, "contactor1Part"),
                            Contactor1ContactPins = GetStringArray(z, "contactor1ContactPins"),
                            Contactor1CoilPins = GetStringArray(z, "contactor1CoilPins"),
                            Contactor2Tag = QualifyTag(GetString(z, "contactor2Tag"), plant, loc),
                            Contactor2Part = GetString(z, "contactor2Part"),
                            Contactor2ContactPins = GetStringArray(z, "contactor2ContactPins"),
                            Contactor2CoilPins = GetStringArray(z, "contactor2CoilPins"),
                            CoilReturnNet = GetString(z, "coilReturnNet")
                        });
                    }
                    cfg.OutputZones = list.ToArray();
                }

                IList plcCh = GetList(d, "plcChannels");
                if (plcCh != null)
                {
                    var list = new List<SafetyPlcChannelSpec>();
                    for (int i = 0; i < plcCh.Count; i++)
                    {
                        var ch = plcCh[i] as IDictionary<string, object>;
                        if (ch == null) continue;
                        list.Add(new SafetyPlcChannelSpec
                        {
                            ChannelName = GetString(ch, "channelName"),
                            Plug = GetString(ch, "plug"),
                            PinCh1 = GetString(ch, "pinCh1"),
                            PinCh2 = GetString(ch, "pinCh2"),
                            AddressCh1 = GetString(ch, "addressCh1"),
                            AddressCh2 = GetString(ch, "addressCh2"),
                            TestPulsePin1 = GetString(ch, "testPulsePin1"),
                            TestPulsePin2 = GetString(ch, "testPulsePin2"),
                            IsOutput = GetBool(ch, "isOutput", false),
                            NetCh1 = GetString(ch, "netCh1"),
                            NetCh2 = GetString(ch, "netCh2"),
                            Description = GetString(ch, "description")
                        });
                    }
                    cfg.PlcChannels = list.ToArray();
                }

                return cfg;
            }

            private static OperatorDoorConfig ParseOperatorDoorConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                string cabLoc = (GetString(d, "cabinetLocation") ?? GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+');
                string doorLoc = (GetString(d, "doorLocation") ?? cabLoc).Trim().TrimStart('+');

                var cfg = new OperatorDoorConfig
                {
                    Plant = plant,
                    CabinetLocation = cabLoc,
                    DoorLocation = doorLoc,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    LegendForm = GetString(d, "legendForm") ?? "STANDARD_PANEL_4COL",
                    SchematicStartPage = GetInt(d, "schematicStartPage", 700),
                    SchematicTitlePrefix = GetString(d, "schematicTitlePrefix") ?? "柜门操作与显示回路",
                    DoorLayoutPage = GetInt(d, "doorLayoutPage", 805),
                    DoorLayoutTitle = GetString(d, "doorLayoutTitle") ?? "柜门正面布置与开孔图",
                    DoorWidthMm = GetPositiveDouble(d, "doorWidthMm", 700.0),
                    DoorHeightMm = GetPositiveDouble(d, "doorHeightMm", 700.0),
                    DoorMarginMm = GetPositiveDouble(d, "doorMarginMm", 40.0),
                    HorizontalPitchMm = GetPositiveDouble(d, "horizontalPitchMm", 45.0),
                    VerticalPitchMm = GetPositiveDouble(d, "verticalPitchMm", 55.0),
                    DxfOverlayPath = ResolveRelativePath(GetString(d, "dxfOverlayPath"), defaults.BaseDirectory),
                    DxfOverlayOffset = GetPoint(d, "dxfOverlayOffset", new PointD(0.0, 0.0)),
                    DxfOverlayScale = GetPositiveDouble(d, "dxfOverlayScale", 1.0),
                    StripTag = QualifyTag(GetString(d, "stripTag"), plant, cabLoc),
                    FeedTerminalPart = GetString(d, "feedTerminalPart"),
                    EarthTerminalPart = GetString(d, "earthTerminalPart"),
                    DoorCableTag = QualifyTag(GetString(d, "doorCableTag"), plant, cabLoc),
                    DoorCableType = GetString(d, "doorCableType"),
                    DoorCableLength = GetString(d, "doorCableLength"),
                    DoorCablePartNumber = GetString(d, "doorCablePartNumber"),
                    CoreMap = defaults.CoreMap,
                    MacroDirectory = ResolveRelativePath(GetString(d, "macroDirectory"), defaults.BaseDirectory) ?? defaults.MacroDirectory,
                    SchematicBottomLeft = GetPoint(d, "schematicBottomLeft", new PointD(32.0, 44.0)),
                    SchematicTopRight = GetPoint(d, "schematicTopRight", new PointD(400.0, 276.0)),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    MaxSchematicColumnsPerPage = GetInt(d, "maxSchematicColumnsPerPage", 6),
                    GenerateSchematic = GetBool(d, "generateSchematic", true),
                    GenerateDoorLayout = GetBool(d, "generateDoorLayout", true),
                    AllowProceduralFallback = defaults.AllowProceduralFallback || GetBool(d, "allowProceduralFallback", false),
                    HmiMacroPath = ResolveAssetPath(GetString(d, "hmiMacroPath"), defaults),
                    HmiNoteLines = GetStringArray(d, "hmiNoteLines"),
                    DoorNoteLines = GetStringArray(d, "doorNoteLines")
                };
                int hmiMacroVar;
                if (TryGetInt(d, "hmiMacroVariant", out hmiMacroVar))
                    cfg.HmiMacroVariant = hmiMacroVar;

                IList devices = GetList(d, "devices");
                var list = new List<OperatorDoorDeviceSpec>();
                if (devices != null)
                {
                    for (int i = 0; i < devices.Count; i++)
                    {
                        var dev = devices[i] as IDictionary<string, object>;
                        if (dev == null) continue;
                        var spec = new OperatorDoorDeviceSpec
                        {
                            DeviceTag = QualifyTag(GetString(dev, "deviceTag"), plant, doorLoc),
                            Kind = ParseEnum(GetString(dev, "kind"), OperatorDeviceKind.PushButtonNO),
                            Description = GetString(dev, "description"),
                            PartNumber = GetString(dev, "partNumber"),
                            ArticleVariant = GetString(dev, "articleVariant") ?? "1",
                            FaceWidthMm = GetDouble(dev, "faceWidthMm", 0.0),
                            FaceHeightMm = GetDouble(dev, "faceHeightMm", 0.0),
                            CutoutWidthMm = GetDouble(dev, "cutoutWidthMm", 0.0),
                            CutoutHeightMm = GetDouble(dev, "cutoutHeightMm", 0.0),
                            RowGroup = GetInt(dev, "rowGroup", -1),
                            PositiveNet = GetString(dev, "positiveNet"),
                            ZeroNet = GetString(dev, "zeroNet"),
                            EarthNet = GetString(dev, "earthNet"),
                            DiNet = GetString(dev, "diNet"),
                            SecondDiNet = GetString(dev, "secondDiNet"),
                            ContactPins = GetStringArray(dev, "contactPins"),
                            SecondContactPins = GetStringArray(dev, "secondContactPins"),
                            LampDoNet = GetString(dev, "lampDoNet"),
                            LampPins = GetStringArray(dev, "lampPins") ?? new[] { "X1", "X2" },
                            LampColor = GetString(dev, "lampColor"),
                            TierNets = GetStringArray(dev, "tierNets"),
                            TierLabels = GetStringArray(dev, "tierLabels"),
                            TierPins = GetStringArray(dev, "tierPins"),
                            CommonPin = GetString(dev, "commonPin"),
                            SupplyPins = GetStringArray(dev, "supplyPins"),
                            SupplyVoltage = GetString(dev, "supplyVoltage"),
                            SupplyKind = GetString(dev, "supplyKind"),
                            EarthPin = GetString(dev, "earthPin") ?? "PE",
                            SupplyBreakerTag = QualifyTag(GetString(dev, "supplyBreakerTag"), plant, cabLoc),
                            SupplyBreakerPart = GetString(dev, "supplyBreakerPart"),
                            IpAddress = GetString(dev, "ipAddress"),
                            Terminals = GetStringArray(dev, "terminals"),
                            PinEvidence = GetString(dev, "pinEvidence")
                        };
                        string shapeText = GetString(dev, "cutoutShape");
                        DoorCutoutShape shape;
                        if (shapeText != null && TryParseEnum<DoorCutoutShape>(shapeText, out shape))
                            spec.CutoutShape = shape;
                        list.Add(spec);
                    }
                }
                cfg.Devices = list.ToArray();
                return cfg;
            }

            private static CabinetPanelOptions ParseCabinetPanelOptions(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                var opts = new CabinetPanelOptions
                {
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    MacroDirectory = ResolveRelativePath(GetString(d, "macroDirectory"), defaults.BaseDirectory) ?? defaults.MacroDirectory,
                    AllowProceduralFallback = defaults.AllowProceduralFallback || (d != null && GetBool(d, "allowProceduralFallback", false))
                };
                if (d == null) return opts;

                string legendForm = GetString(d, "legendForm");
                if (!String.IsNullOrWhiteSpace(legendForm)) opts.LegendForm = legendForm;
                opts.PlateWidthMm = GetPositiveDouble(d, "plateWidthMm", opts.PlateWidthMm);
                opts.PlateHeightMm = GetPositiveDouble(d, "plateHeightMm", opts.PlateHeightMm);
                opts.ShellWidthMm = GetPositiveDouble(d, "shellWidthMm", opts.ShellWidthMm);
                opts.ShellHeightMm = GetPositiveDouble(d, "shellHeightMm", opts.ShellHeightMm);
                opts.StartPageNumber = GetInt(d, "startPageNumber", opts.StartPageNumber);
                opts.DuctHeightMm = GetPositiveDouble(d, "ductHeightMm", opts.DuctHeightMm);
                opts.MinDuctClearanceMm = GetPositiveDouble(d, "minDuctClearanceMm", opts.MinDuctClearanceMm);
                opts.DeviceGapMm = GetPositiveDouble(d, "deviceGapMm", opts.DeviceGapMm);
                opts.TerminalStripGapMm = GetPositiveDouble(d, "terminalStripGapMm", opts.TerminalStripGapMm);
                opts.SideMarginMm = GetPositiveDouble(d, "sideMarginMm", opts.SideMarginMm);
                opts.TopBottomMarginMm = GetPositiveDouble(d, "topBottomMarginMm", opts.TopBottomMarginMm);
                opts.MaxLegendRowsPerPage = GetInt(d, "maxLegendRowsPerPage", opts.MaxLegendRowsPerPage);
                opts.GroupTerminalStrips = GetBool(d, "groupTerminalStrips", opts.GroupTerminalStrips);
                opts.IncludeIoReserve = GetBool(d, "includeIoReserve", opts.IncludeIoReserve);
                opts.IoReserveWidthMm = GetDouble(d, "ioReserveWidthMm", opts.IoReserveWidthMm);
                opts.DrawR05DuctDiagonals = GetBool(d, "drawR05DuctDiagonals", opts.DrawR05DuctDiagonals);
                opts.DrawDinRails = GetBool(d, "drawDinRails", opts.DrawDinRails);
                opts.AlternateDenseItemNumbers = GetBool(d, "alternateDenseItemNumbers", opts.AlternateDenseItemNumbers);
                string sheetHeaderText = GetString(d, "sheetHeaderText");
                if (!String.IsNullOrWhiteSpace(sheetHeaderText)) opts.SheetHeaderText = sheetHeaderText;
                string ductSpecLabel = GetString(d, "ductSpecLabel");
                if (!String.IsNullOrWhiteSpace(ductSpecLabel)) opts.DuctSpecLabel = ductSpecLabel;
                string[] zones = GetStringArray(d, "zoneLabels");
                if (zones != null && zones.Length > 0) opts.ZoneLabels = zones;
                string prefix = GetString(d, "cabinetPrefix");
                if (!String.IsNullOrWhiteSpace(prefix)) opts.CabinetPrefix = prefix;

                IDictionary<string, object> descObj = GetDict(d, "descriptions");
                if (descObj != null)
                {
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var pair in descObj)
                    {
                        string val = pair.Value as string;
                        if (!String.IsNullOrWhiteSpace(pair.Key) && val != null)
                            map[pair.Key] = val;
                    }
                    opts.Descriptions = map;
                }
                return opts;
            }

            private static FinishProjectOptions ParseFinishOptions(
                IDictionary<string, object> d,
                ProjectBlueprintBuildOptions buildOpts,
                EplanApiToolkit.CableCoreMap coreMap)
            {
                var opts = new FinishProjectOptions
                {
                    AutoBalanceInterruptions = GetBool(d, "autoBalanceInterruptions", true),
                    ThrowOnUnpairedInterruptions = GetBool(d, "throwOnUnpairedInterruptions", buildOpts.ThrowOnUnpairedInterruptions),
                    GenerateConnections = GetBool(d, "generateConnections", true),
                    GenerateAllConnections = GetBool(d, "generateAllConnections", true),
                    ApplyPendingCableCrossings = GetBool(d, "applyPendingCableCrossings", true),
                    ApplyLocationPrefix = GetBool(d, "applyLocationPrefix", true),
                    NormalizeWireLabelsAndColors = GetBool(d, "normalizeWireLabelsAndColors", true),
                    CableCores = coreMap
                };
                return opts;
            }

            private static StandardReportsConfig ParseStandardReportsConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                var cfg = new StandardReportsConfig
                {
                    Plant = GetString(d, "plant") ?? defaults.Plant,
                    Location = (GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+')
                };
                if (d == null) return cfg;

                string mode = GetString(d, "deliveryMode");
                if (!String.IsNullOrWhiteSpace(mode)) cfg.DeliveryMode = mode;
                cfg.IncludeTitlePage = GetBool(d, "includeTitlePage", cfg.IncludeTitlePage);
                cfg.IncludeTableOfContents = GetBool(d, "includeTableOfContents", cfg.IncludeTableOfContents);
                cfg.IncludePartsSumList = GetBool(d, "includePartsSumList", cfg.IncludePartsSumList);
                cfg.IncludeConnectionList = GetBool(d, "includeConnectionList", cfg.IncludeConnectionList);
                cfg.IncludeStructIdentifierOverview = GetBool(d, "includeStructIdentifierOverview", cfg.IncludeStructIdentifierOverview);
                cfg.AutoDiscoverInstalledForms = GetBool(d, "autoDiscoverInstalledForms", cfg.AutoDiscoverInstalledForms);
                cfg.ReportBandStart = GetInt(d, "reportBandStart", cfg.ReportBandStart);
                cfg.StepPerReportType = GetInt(d, "stepPerReportType", cfg.StepPerReportType);
                cfg.RefreshTableOfContentsLast = GetBool(d, "refreshTableOfContentsLast", cfg.RefreshTableOfContentsLast);
                cfg.FailOnMissingRequired = GetBool(d, "failOnMissingRequired", cfg.FailOnMissingRequired);
                cfg.PruneUnusedArticles = GetBool(d, "pruneUnusedArticles", cfg.PruneUnusedArticles);

                string[] extraDirs = GetStringArray(d, "additionalFormDirectories");
                if (extraDirs != null)
                {
                    cfg.AdditionalFormDirectories = extraDirs
                        .Select(dir => ResolveRelativePath(dir, defaults.BaseDirectory))
                        .Where(dir => !String.IsNullOrWhiteSpace(dir))
                        .ToArray();
                }

                IDictionary<string, object> overrides = GetDict(d, "formOverrides");
                if (overrides != null)
                {
                    foreach (var pair in overrides)
                    {
                        DocumentType docType;
                        string formFile = pair.Value as string;
                        if (TryParseEnum<DocumentType>(pair.Key, out docType) && !String.IsNullOrWhiteSpace(formFile))
                            cfg.FormOverrides[docType] = formFile.Trim();
                    }
                }

                IList specs = GetList(d, "formSpecs");
                if (specs != null && specs.Count > 0)
                {
                    var specList = new List<ReportFormSpec>();
                    for (int i = 0; i < specs.Count; i++)
                    {
                        var sp = specs[i] as IDictionary<string, object>;
                        if (sp == null) continue;
                        DocumentType docType;
                        if (!TryParseEnum<DocumentType>(GetString(sp, "reportType"), out docType)) continue;
                        specList.Add(new ReportFormSpec(
                            docType,
                            GetString(sp, "formFileName"),
                            GetInt(sp, "startPageCounter", cfg.ReportBandStart + i * cfg.StepPerReportType)));
                    }
                    cfg.FormSpecs = specList;
                }

                return cfg;
            }

            private static RoutingOverviewConfig ParseRoutingOverviewConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                var cfg = new RoutingOverviewConfig
                {
                    Plant = GetString(d, "plant") ?? defaults.Plant,
                    Cabinet = (GetString(d, "cabinet") ?? GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+'),
                    PageCounter = GetString(d, "pageCounter") ?? "2",
                    PageTitle = GetString(d, "pageTitle") ?? "设备布局与动力/弱电走线总览",
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    PageType = ParseEnum(GetString(d, "pageType"), DocumentType.Overview),
                    LegendOriginX = GetDouble(d, "legendOriginX", 310.0),
                    LegendTopY = GetDouble(d, "legendTopY", 258.0),
                    LegendCol1WidthMm = GetPositiveDouble(d, "legendCol1WidthMm", 26.0),
                    LegendCol2WidthMm = GetPositiveDouble(d, "legendCol2WidthMm", 60.0),
                    LegendRowHeightMm = GetPositiveDouble(d, "legendRowHeightMm", 6.2),
                    LegendCol1Header = GetString(d, "legendCol1Header") ?? "符号",
                    LegendCol2Header = GetString(d, "legendCol2Header") ?? "名称",
                    AutoAppendRouteLegend = GetBool(d, "autoAppendRouteLegend", true),
                    Notes = GetStringArray(d, "notes") ?? new string[0]
                };

                IList eqs = GetList(d, "equipmentOutlines");
                if (eqs != null)
                {
                    var list = new List<RoutingEquipmentOutline>();
                    for (int i = 0; i < eqs.Count; i++)
                    {
                        var eq = eqs[i] as IDictionary<string, object>;
                        if (eq == null) continue;
                        list.Add(new RoutingEquipmentOutline
                        {
                            SymbolCode = GetString(eq, "symbolCode"),
                            Name = GetString(eq, "name"),
                            X = GetDouble(eq, "x", 0.0),
                            Y = GetDouble(eq, "y", 0.0),
                            Width = GetDouble(eq, "width", 0.0),
                            Height = GetDouble(eq, "height", 0.0),
                            Dashed = GetBool(eq, "dashed", false),
                            ColorId = (short)GetInt(eq, "colorId", 0),
                            LineWidthMm = GetPositiveDouble(eq, "lineWidthMm", 0.24),
                            IncludeInLegend = GetBool(eq, "includeInLegend", true)
                        });
                    }
                    cfg.EquipmentOutlines = list.ToArray();
                }

                IList cabs = GetList(d, "cabinets");
                if (cabs != null)
                {
                    var list = new List<RoutingCabinetBox>();
                    for (int i = 0; i < cabs.Count; i++)
                    {
                        var cab = cabs[i] as IDictionary<string, object>;
                        if (cab == null) continue;
                        list.Add(new RoutingCabinetBox
                        {
                            SymbolCode = GetString(cab, "symbolCode"),
                            Name = GetString(cab, "name"),
                            X = GetDouble(cab, "x", 0.0),
                            Y = GetDouble(cab, "y", 0.0),
                            Width = GetDouble(cab, "width", 0.0),
                            Height = GetDouble(cab, "height", 0.0),
                            IsFieldBox = GetBool(cab, "isFieldBox", false),
                            ColorId = (short)GetInt(cab, "colorId", 134),
                            LineWidthMm = GetPositiveDouble(cab, "lineWidthMm", 0.28),
                            IncludeInLegend = GetBool(cab, "includeInLegend", true)
                        });
                    }
                    cfg.Cabinets = list.ToArray();
                }

                IList routes = GetList(d, "routes");
                if (routes != null)
                {
                    var list = new List<RoutingPathSpec>();
                    for (int i = 0; i < routes.Count; i++)
                    {
                        var r = routes[i] as IDictionary<string, object>;
                        if (r == null) continue;
                        PointD[] pts = GetPointArray(r, "waypoints");
                        var rpts = new RoutingPoint[pts == null ? 0 : pts.Length];
                        for (int k = 0; k < rpts.Length; k++)
                            rpts[k] = new RoutingPoint(pts[k].X, pts[k].Y);
                        list.Add(new RoutingPathSpec
                        {
                            Kind = ParseEnum(GetString(r, "kind"), RoutingPathKind.Power),
                            Label = GetString(r, "label"),
                            Waypoints = rpts,
                            SegmentLengthsMeters = GetDoubleArray(r, "segmentLengthsMeters"),
                            RequireOrthogonal = GetBool(r, "requireOrthogonal", true),
                            ShowNodes = GetBool(r, "showNodes", true),
                            ShowLengthLabels = GetBool(r, "showLengthLabels", true),
                            ColorId = (short)GetInt(r, "colorId", 0),
                            LineWidthMm = GetDouble(r, "lineWidthMm", 0.0),
                            DashMm = GetPositiveDouble(r, "dashMm", 2.5),
                            GapMm = GetDouble(r, "gapMm", 1.5)
                        });
                    }
                    cfg.Routes = list.ToArray();
                }

                IList legendRows = GetList(d, "legendRows");
                if (legendRows != null)
                {
                    var list = new List<RoutingLegendRow>();
                    for (int i = 0; i < legendRows.Count; i++)
                    {
                        var lr = legendRows[i] as IDictionary<string, object>;
                        if (lr == null) continue;
                        list.Add(new RoutingLegendRow
                        {
                            Symbol = GetString(lr, "symbol"),
                            Name = GetString(lr, "name"),
                            LineKind = ParseEnum(GetString(lr, "lineKind"), RoutingLegendLineKind.None)
                        });
                    }
                    cfg.LegendRows = list.ToArray();
                }

                return cfg;
            }

            private static InterCabinetFeedBatchConfig ParseInterCabinetFeedBatchConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string batchPlant = GetString(d, "defaultPlant") ?? GetString(d, "plant") ?? defaults.Plant;
                string batchSrcCab = (GetString(d, "defaultSourceCabinet") ?? GetString(d, "sourceCabinet") ?? defaults.Location).Trim().TrimStart('+');

                var cfg = new InterCabinetFeedBatchConfig
                {
                    DefaultPlant = batchPlant,
                    DefaultSourceCabinet = batchSrcCab,
                    DefaultFrame = GetString(d, "defaultFrame") ?? GetString(d, "frame") ?? defaults.Frame,
                    SourcePageCounter = GetString(d, "sourcePageCounter") ?? "12",
                    SourcePageTitle = GetString(d, "sourcePageTitle") ?? "跨柜出线馈电",
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    AreaLeft = GetDouble(d, "areaLeft", 32.0),
                    AreaRight = GetDouble(d, "areaRight", 400.0),
                    AreaBottom = GetDouble(d, "areaBottom", 44.0),
                    AreaTop = GetDouble(d, "areaTop", 268.0),
                    CoreMap = defaults.CoreMap
                };

                IList feeds = GetList(d, "feeds");
                var list = new List<InterCabinetFeedSpec>();
                if (feeds != null)
                {
                    for (int i = 0; i < feeds.Count; i++)
                    {
                        var f = feeds[i] as IDictionary<string, object>;
                        if (f == null) continue;
                        string srcPlant = GetString(f, "sourcePlant") ?? batchPlant;
                        string srcCab = (GetString(f, "sourceCabinet") ?? batchSrcCab).Trim().TrimStart('+');
                        string dstPlant = GetString(f, "targetPlant") ?? srcPlant;
                        string dstCab = (GetString(f, "targetCabinet") ?? srcCab).Trim().TrimStart('+');
                        list.Add(new InterCabinetFeedSpec
                        {
                            FeedId = GetString(f, "feedId"),
                            Kind = ParseEnum(GetString(f, "kind"), InterCabinetFeedKind.Power),
                            SourcePlant = srcPlant,
                            SourceCabinet = srcCab,
                            TargetPlant = dstPlant,
                            TargetCabinet = dstCab,
                            SourcePageCounter = GetString(f, "sourcePageCounter"),
                            SourcePageTitle = GetString(f, "sourcePageTitle"),
                            TargetPageCounter = GetString(f, "targetPageCounter"),
                            TargetPageTitle = GetString(f, "targetPageTitle"),
                            SourceBreakerTag = GetString(f, "sourceBreakerTag"),
                            SourceBreakerPart = GetString(f, "sourceBreakerPart"),
                            SourceStripTag = GetString(f, "sourceStripTag"),
                            CableTag = GetString(f, "cableTag"),
                            CableType = GetString(f, "cableType"),
                            CableLength = GetString(f, "cableLength"),
                            CablePart = GetString(f, "cablePart"),
                            TargetBreakerTag = GetString(f, "targetBreakerTag"),
                            TargetBreakerPart = GetString(f, "targetBreakerPart"),
                            Description = GetString(f, "description"),
                            Conductors = GetStringArray(f, "conductors"),
                            CoreIds = GetStringArray(f, "coreIds"),
                            SourceIncomingNets = GetStringArray(f, "sourceIncomingNets"),
                            TargetBusNets = GetStringArray(f, "targetBusNets"),
                            SourceTerminals = GetStringArray(f, "sourceTerminals"),
                            NetworkPrefix = GetString(f, "networkPrefix"),
                            ProtectedPoles = GetInt(f, "protectedPoles", 0),
                            FeedTerminalPart = GetString(f, "feedTerminalPart"),
                            NeutralTerminalPart = GetString(f, "neutralTerminalPart"),
                            EarthTerminalPart = GetString(f, "earthTerminalPart"),
                            TargetBusStarSource = GetBool(f, "targetBusStarSource", false)
                        });
                    }
                }
                cfg.Feeds = list.ToArray();
                return cfg;
            }

            private static ValveRelayConfig ParseValveRelayConfig(
                IDictionary<string, object> relay,
                string plant,
                string loc)
            {
                if (relay == null) return null;
                return new ValveRelayConfig
                {
                    Tag = QualifyTag(GetString(relay, "tag"), plant, loc),
                    PartNumber = GetString(relay, "partNumber"),
                    CoilCommonNet = GetString(relay, "coilCommonNet"),
                    ValveFeedNet = GetString(relay, "valveFeedNet"),
                    CoilPins = GetStringArray(relay, "coilPins") ?? new[] { "A1", "A2" },
                    ContactPins = GetStringArray(relay, "contactPins") ?? new[] { "13", "14" },
                    NormallyClosed = GetBool(relay, "normallyClosed", false)
                };
            }

            private static FieldLoopBatchConfig ParseFieldLoopBatchConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                string loc = (GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+');
                string fieldLoc = (GetString(d, "fieldLocation") ?? defaults.FieldLocation).Trim().TrimStart('+');

                var cfg = new FieldLoopBatchConfig
                {
                    Plant = plant,
                    Location = loc,
                    FieldLocation = fieldLoc,
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    StartPageCounter = GetInt(d, "startPageCounter", GetInt(d, "startPageNumber", 200)),
                    PageTitlePrefix = GetString(d, "pageTitlePrefix") ?? "现场执行器回路",
                    BottomLeft = GetPoint(d, "bottomLeft", defaults.BottomLeft),
                    TopRight = GetPoint(d, "topRight", defaults.TopRight),
                    GridMm = GetPositiveDouble(d, "gridMm", defaults.GridMm),
                    MaxColumnsPerPage = GetInt(d, "maxColumnsPerPage", 8),
                    MinColumnPitchMm = GetPositiveDouble(d, "minColumnPitchMm", 32.0),
                    MaxColumnPitchMm = GetPositiveDouble(d, "maxColumnPitchMm", 48.0),
                    MarginMm = GetDouble(d, "marginMm", 8.0),
                    LabelRotateThresholdMm = GetPositiveDouble(d, "labelRotateThresholdMm", 28.0),
                    GroupByLocation = GetBool(d, "groupByLocation", false),
                    NoteLines = GetStringArray(d, "noteLines"),
                    CoreMap = defaults.CoreMap
                };

                IList entries = GetList(d, "entries");
                var list = new List<FieldLoopEntry>();
                if (entries != null)
                {
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var e = entries[i] as IDictionary<string, object>;
                        if (e == null) continue;
                        FieldLoopKind kind = ParseEnum(GetString(e, "kind"), FieldLoopKind.SingleSolenoidValve);
                        string defaultTagLoc = kind == FieldLoopKind.RelayCoil ? loc : fieldLoc;
                        double cableLen;
                        var item = new FieldLoopEntry
                        {
                            Kind = kind,
                            Tag = QualifyTag(GetString(e, "tag"), plant, defaultTagLoc),
                            Description = GetString(e, "description"),
                            PartNumber = GetString(e, "partNumber"),
                            ArticleVariant = GetArticleVariant(e),
                            DevicePins = GetStringArray(e, "devicePins"),
                            StripTag = QualifyTag(GetString(e, "stripTag"), plant, loc),
                            TerminalNumbers = GetStringArray(e, "terminalNumbers"),
                            ControlNet = GetString(e, "controlNet"),
                            CommonNet = GetString(e, "commonNet"),
                            SupplyNet = GetString(e, "supplyNet"),
                            OutputSide = ParseEnum(GetString(e, "outputSide"), FieldOutputSide.HighSide),
                            Relay = ParseValveRelayConfig(GetDict(e, "relay"), plant, loc),
                            RelayContactPins = GetStringArray(e, "relayContactPins"),
                            RelayContactNormallyClosed = GetBool(e, "relayContactNormallyClosed", false),
                            RelayContactFeedNet = GetString(e, "relayContactFeedNet"),
                            RelayContactOutputNet = GetString(e, "relayContactOutputNet"),
                            CoilBTag = QualifyTag(GetString(e, "coilBTag"), plant, fieldLoc),
                            CoilBDescription = GetString(e, "coilBDescription"),
                            CoilBDoNet = GetString(e, "coilBDoNet"),
                            CoilBPins = GetStringArray(e, "coilBPins"),
                            CoilBTerminalNumbers = GetStringArray(e, "coilBTerminalNumbers"),
                            CoilBRelay = ParseValveRelayConfig(GetDict(e, "coilBRelay"), plant, loc),
                            CoilBCableTag = QualifyTag(GetString(e, "coilBCableTag"), plant, loc),
                            CoilBCableCoreIds = GetStringArray(e, "coilBCableCoreIds"),
                            ExtendFeedbackTag = QualifyTag(GetString(e, "extendFeedbackTag"), plant, fieldLoc),
                            ExtendFeedbackDescription = GetString(e, "extendFeedbackDescription"),
                            ExtendFeedbackPartNumber = GetString(e, "extendFeedbackPartNumber"),
                            ExtendFeedbackDiNet = GetString(e, "extendFeedbackDiNet"),
                            ExtendFeedbackPins = GetStringArray(e, "extendFeedbackPins"),
                            ExtendFeedbackTerminalNumbers = GetStringArray(e, "extendFeedbackTerminalNumbers"),
                            RetractFeedbackTag = QualifyTag(GetString(e, "retractFeedbackTag"), plant, fieldLoc),
                            RetractFeedbackDescription = GetString(e, "retractFeedbackDescription"),
                            RetractFeedbackPartNumber = GetString(e, "retractFeedbackPartNumber"),
                            RetractFeedbackDiNet = GetString(e, "retractFeedbackDiNet"),
                            RetractFeedbackPins = GetStringArray(e, "retractFeedbackPins"),
                            RetractFeedbackTerminalNumbers = GetStringArray(e, "retractFeedbackTerminalNumbers"),
                            FeedbackPositiveNet = GetString(e, "feedbackPositiveNet"),
                            FeedbackZeroNet = GetString(e, "feedbackZeroNet"),
                            FeedbackStripTag = QualifyTag(GetString(e, "feedbackStripTag"), plant, loc),
                            FeedbackSensorOutput = ParseEnum(GetString(e, "feedbackSensorOutput"), SensorOutput.Pnp),
                            FeedbackPinEvidence = GetString(e, "feedbackPinEvidence"),
                            SensorOutput = ParseEnum(GetString(e, "sensorOutput"), SensorOutput.Pnp),
                            MagneticSensor = GetBool(e, "magneticSensor", false),
                            NormallyClosed = GetBool(e, "normallyClosed", false),
                            SensorVariant = GetInt(e, "sensorVariant", 6),
                            SensorNativePinIndices = GetIntArray(e, "sensorNativePinIndices"),
                            PinEvidence = GetString(e, "pinEvidence"),
                            ButtonContact = ParseEnum(GetString(e, "buttonContact"), ButtonDiContact.PushButton),
                            MainContact = GetBool(e, "mainContact", true),
                            Cable = ParseFieldCableConfig(GetDict(e, "cable"), plant, loc, defaults),
                            CableTag = QualifyTag(GetString(e, "cableTag"), plant, loc),
                            CableType = GetString(e, "cableType"),
                            CablePartNumber = GetString(e, "cablePartNumber"),
                            CableLengthMeters = TryGetDouble(e, "cableLengthMeters", out cableLen) && cableLen > 0.0 ? (double?)cableLen : null,
                            CableWireCount = GetInt(e, "cableWireCount", 0),
                            CableCoreIds = GetStringArray(e, "cableCoreIds"),
                            SupplyKind = GetString(e, "supplyKind"),
                            NeutralNet = GetString(e, "neutralNet"),
                            IncludePe = GetBool(e, "includePe", false),
                            EarthNet = GetString(e, "earthNet") ?? "PE",
                            PeTerminalNumber = GetString(e, "peTerminalNumber"),
                            PePin = GetString(e, "pePin") ?? "PE",
                            PeCoreId = GetString(e, "peCoreId") ?? "GNYE",
                            LocationGroup = GetString(e, "locationGroup"),
                            LocationLabel = GetString(e, "locationLabel")
                        };
                        var ac = GetDict(e, "actuatedContact");
                        if (ac != null)
                        {
                            item.ActuatedContact = new ActuatedContactConfig
                            {
                                Symbol = GetString(ac, "symbol"),
                                FunctionDefinitionName = GetString(ac, "functionDefinitionName"),
                                Evidence = GetString(ac, "evidence"),
                                Variant = GetInt(ac, "variant", 0),
                                Actuator = ParseEnum(GetString(ac, "actuator"), ButtonDiContact.Selector),
                                NormallyClosed = GetBool(ac, "normallyClosed", false)
                            };
                        }
                        list.Add(item);
                    }
                }
                cfg.Entries = list.ToArray();
                return cfg;
            }

            private static PlcIpOverviewConfig ParsePlcIpOverviewConfig(
                IDictionary<string, object> d,
                ProjectDefaults defaults)
            {
                string plant = GetString(d, "plant") ?? defaults.Plant;
                string cab = (GetString(d, "cabinet") ?? GetString(d, "location") ?? defaults.Location).Trim().TrimStart('+');

                var cfg = new PlcIpOverviewConfig
                {
                    Plant = plant,
                    Cabinet = cab,
                    PageCounter = GetString(d, "pageCounter") ?? "100",
                    PageTitle = GetString(d, "pageTitle") ?? "PLC 主站总览与全机 IP 地址总表",
                    Frame = GetString(d, "frame") ?? defaults.Frame,
                    PageType = ParseEnum(GetString(d, "pageType"), DocumentType.Circuit),
                    TableTitle = GetString(d, "tableTitle") ?? "全机以太网 / PROFINET IP 地址总表",
                    PlcTag = GetString(d, "plcTag"),
                    PlcName = GetString(d, "plcName") ?? "主站 PLC 控制器",
                    PlcPartNumber = GetString(d, "plcPartNumber"),
                    PlcIpAddress = GetString(d, "plcIpAddress"),
                    PlcInterfaceName = GetString(d, "plcInterfaceName") ?? "PROFINET",
                    PlcProtocol = GetString(d, "plcProtocol") ?? "PROFINET",
                    PlcMacroPath = ResolveAssetPath(GetString(d, "plcMacroPath"), defaults),
                    PlcMacroVariant = GetInt(d, "plcMacroVariant", 0),
                    PlcIsMainFunction = GetBool(d, "plcIsMainFunction", true),
                    IncludePlcMasterInTable = GetBool(d, "includePlcMasterInTable", true),
                    SupplyPositiveNet = GetString(d, "supplyPositiveNet"),
                    SupplyZeroNet = GetString(d, "supplyZeroNet"),
                    EarthNet = GetString(d, "earthNet"),
                    SupplyPositivePin = GetString(d, "supplyPositivePin") ?? "L+",
                    SupplyZeroPin = GetString(d, "supplyZeroPin") ?? "M",
                    EarthPin = GetString(d, "earthPin") ?? "PE",
                    DefaultSubnetPrefix = GetString(d, "defaultSubnetPrefix") ?? "/24",
                    FirstPageMaxRows = GetInt(d, "firstPageMaxRows", 20),
                    ContinuationPageMaxRows = GetInt(d, "continuationPageMaxRows", 26),
                    RowHeightMm = GetPositiveDouble(d, "rowHeightMm", 8.0)
                };

                IList external = GetList(d, "externalEntries");
                if (external != null)
                {
                    var list = new List<NetworkIpEntry>();
                    for (int i = 0; i < external.Count; i++)
                    {
                        var en = external[i] as IDictionary<string, object>;
                        if (en == null) continue;
                        list.Add(new NetworkIpEntry
                        {
                            DeviceTag = GetString(en, "deviceTag"),
                            Location = GetString(en, "location"),
                            DeviceName = GetString(en, "deviceName"),
                            ModelOrPart = GetString(en, "modelOrPart"),
                            InterfaceName = GetString(en, "interfaceName"),
                            IpAddress = GetString(en, "ipAddress"),
                            SubnetMaskOrPrefix = GetString(en, "subnetMaskOrPrefix"),
                            Protocol = GetString(en, "protocol"),
                            DetailPage = GetString(en, "detailPage"),
                            Remark = GetString(en, "remark"),
                            IsExternal = GetBool(en, "isExternal", true)
                        });
                    }
                    cfg.ExternalEntries = list.ToArray();
                }

                return cfg;
            }

            // -----------------------------------------------------------------
            // Utility Helpers (JSON, Paths, Tags, Page & Core Counting)
            // -----------------------------------------------------------------

            private static bool TryParseRootObject(string jsonText, out IDictionary<string, object> root, out string error)
            {
                root = null;
                error = null;
                var serializer = new JavaScriptSerializer
                {
                    MaxJsonLength = Int32.MaxValue,
                    RecursionLimit = 192
                };
                object raw;
                try
                {
                    raw = serializer.DeserializeObject(jsonText);
                }
                catch (ArgumentException ex)
                {
                    error = "Malformed blueprint JSON: " + ex.Message;
                    return false;
                }
                catch (InvalidOperationException ex)
                {
                    error = "Malformed blueprint JSON: " + ex.Message;
                    return false;
                }
                root = raw as IDictionary<string, object>;
                if (root == null)
                {
                    error = "Blueprint JSON root must be an object.";
                    return false;
                }
                return true;
            }

            private static bool HasKey(IDictionary<string, object> dict, string key)
            {
                object dummy;
                return TryGetCaseInsensitive(dict, key, out dummy);
            }

            private static bool TryGetCaseInsensitive(IDictionary<string, object> dict, string key, out object value)
            {
                value = null;
                if (dict == null || String.IsNullOrEmpty(key)) return false;
                if (dict.TryGetValue(key, out value)) return true;
                foreach (var pair in dict)
                {
                    if (String.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                    {
                        value = pair.Value;
                        return true;
                    }
                }
                return false;
            }

            private static object GetRaw(IDictionary<string, object> dict, string key)
            {
                object value;
                return TryGetCaseInsensitive(dict, key, out value) ? value : null;
            }

            private static IDictionary<string, object> GetDict(IDictionary<string, object> dict, string key)
            {
                return GetRaw(dict, key) as IDictionary<string, object>;
            }

            private static IList GetList(IDictionary<string, object> dict, string key)
            {
                return GetRaw(dict, key) as IList;
            }

            private static IList<IDictionary<string, object>> GetDictItems(IDictionary<string, object> root, string key)
            {
                var result = new List<IDictionary<string, object>>();
                object raw = GetRaw(root, key);
                if (raw == null) return result;
                var list = raw as IList;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var item = list[i] as IDictionary<string, object>;
                        if (item != null && GetBool(item, "enabled", true))
                            result.Add(item);
                    }
                    return result;
                }
                var single = raw as IDictionary<string, object>;
                if (single != null && GetBool(single, "enabled", true))
                    result.Add(single);
                return result;
            }

            private static string GetString(IDictionary<string, object> dict, string key)
            {
                object raw = GetRaw(dict, key);
                if (raw == null) return null;
                string text = raw as string;
                if (text == null && (raw is int || raw is long || raw is decimal || raw is double))
                    text = Convert.ToString(raw, CultureInfo.InvariantCulture);
                return String.IsNullOrWhiteSpace(text) ? null : text.Trim();
            }

            private static bool GetBool(IDictionary<string, object> dict, string key, bool fallback)
            {
                object raw = GetRaw(dict, key);
                if (raw == null) return fallback;
                if (raw is bool) return (bool)raw;
                string text = raw as string;
                if (text != null)
                {
                    bool parsed;
                    if (Boolean.TryParse(text.Trim(), out parsed)) return parsed;
                }
                return fallback;
            }

            private static string GetArticleVariant(IDictionary<string, object> dict, string specificKey = null)
            {
                if (dict == null) return "1";
                if (!String.IsNullOrWhiteSpace(specificKey))
                {
                    string specific = GetString(dict, specificKey);
                    if (!String.IsNullOrWhiteSpace(specific)) return specific;
                }
                return GetString(dict, "articleVariant") ?? GetString(dict, "variant") ?? "1";
            }

            private static bool TryConvertInt(object raw, out int value)
            {
                value = 0;
                if (raw == null || raw is bool) return false;
                if (raw is int) { value = (int)raw; return true; }
                if (raw is long)
                {
                    long l = (long)raw;
                    if (l < Int32.MinValue || l > Int32.MaxValue) return false;
                    value = (int)l;
                    return true;
                }
                if (raw is decimal)
                {
                    decimal dec = (decimal)raw;
                    if (dec != Math.Truncate(dec) || dec < Int32.MinValue || dec > Int32.MaxValue) return false;
                    value = (int)dec;
                    return true;
                }
                if (raw is double)
                {
                    double d = (double)raw;
                    if (Double.IsNaN(d) || Double.IsInfinity(d) || Math.Abs(d - Math.Round(d)) > 1e-6 ||
                        d < Int32.MinValue || d > Int32.MaxValue)
                        return false;
                    value = (int)Math.Round(d);
                    return true;
                }
                string text = raw as string;
                return text != null && Int32.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            }

            private static bool TryGetInt(IDictionary<string, object> dict, string key, out int value)
            {
                return TryConvertInt(GetRaw(dict, key), out value);
            }

            private static int GetInt(IDictionary<string, object> dict, string key, int fallback)
            {
                int value;
                return TryGetInt(dict, key, out value) ? value : fallback;
            }

            private static bool TryGetDouble(IDictionary<string, object> dict, string key, out double value)
            {
                value = 0.0;
                object raw = GetRaw(dict, key);
                if (raw == null || raw is bool) return false;
                if (raw is double) { value = (double)raw; return !Double.IsNaN(value) && !Double.IsInfinity(value); }
                if (raw is int) { value = (int)raw; return true; }
                if (raw is long) { value = (long)raw; return true; }
                if (raw is decimal) { value = (double)(decimal)raw; return true; }
                string text = raw as string;
                return text != null &&
                    Double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                    !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static double GetDouble(IDictionary<string, object> dict, string key, double fallback)
            {
                double value;
                return TryGetDouble(dict, key, out value) ? value : fallback;
            }

            private static double GetPositiveDouble(IDictionary<string, object> dict, string key, double fallback)
            {
                double value;
                return TryGetDouble(dict, key, out value) && value > 0.0 ? value : fallback;
            }

            private static string[] GetStringArray(IDictionary<string, object> dict, string key)
            {
                IList list = GetList(dict, key);
                if (list == null) return null;
                var result = new string[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    object item = list[i];
                    result[i] = item == null ? "" : Convert.ToString(item, CultureInfo.InvariantCulture).Trim();
                }
                return result;
            }

            private static int[] GetIntArray(IDictionary<string, object> dict, string key)
            {
                object raw = GetRaw(dict, key);
                if (raw == null) return null;
                IList list = raw as IList;
                if (list == null)
                    throw new InvalidDataException("Expected an integer array for '" + key + "'.");
                var result = new int[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    int parsed;
                    if (!TryConvertInt(list[i], out parsed))
                    {
                        string valText = list[i] == null ? "null" : Convert.ToString(list[i], CultureInfo.InvariantCulture);
                        throw new InvalidDataException("Invalid integer at '" + key + "[" +
                            i.ToString(CultureInfo.InvariantCulture) + "]': '" + valText + "'.");
                    }
                    result[i] = parsed;
                }
                return result;
            }

            private static double[] GetDoubleArray(IDictionary<string, object> dict, string key)
            {
                IList list = GetList(dict, key);
                if (list == null) return null;
                var result = new double[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    double parsed;
                    if (!TryConvertDouble(list[i], out parsed))
                    {
                        string valText = list[i] == null ? "null" : Convert.ToString(list[i], CultureInfo.InvariantCulture);
                        throw new InvalidDataException("Invalid number at '" + key + "[" +
                            i.ToString(CultureInfo.InvariantCulture) + "]': '" + valText + "'.");
                    }
                    result[i] = parsed;
                }
                return result;
            }

            private static bool TryParsePointValue(object raw, out PointD point)
            {
                point = new PointD(0.0, 0.0);
                if (raw == null) return false;
                var list = raw as IList;
                if (list != null && list.Count == 2)
                {
                    double x, y;
                    if (TryConvertDouble(list[0], out x) && TryConvertDouble(list[1], out y))
                    {
                        point = new PointD(x, y);
                        return true;
                    }
                    return false;
                }
                var obj = raw as IDictionary<string, object>;
                if (obj != null)
                {
                    double x, y;
                    if (TryGetDouble(obj, "x", out x) && TryGetDouble(obj, "y", out y))
                    {
                        point = new PointD(x, y);
                        return true;
                    }
                }
                return false;
            }

            private static bool TryConvertDouble(object raw, out double value)
            {
                value = 0.0;
                if (raw == null || raw is bool) return false;
                if (raw is double) { value = (double)raw; return !Double.IsNaN(value) && !Double.IsInfinity(value); }
                if (raw is int) { value = (int)raw; return true; }
                if (raw is long) { value = (long)raw; return true; }
                if (raw is decimal) { value = (double)(decimal)raw; return true; }
                string text = raw as string;
                return text != null &&
                    Double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                    !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static bool TryGetPoint(IDictionary<string, object> dict, string key, out PointD point)
            {
                return TryParsePointValue(GetRaw(dict, key), out point);
            }

            private static PointD GetPoint(IDictionary<string, object> dict, string key, PointD fallback)
            {
                PointD pt;
                return TryGetPoint(dict, key, out pt) ? pt : fallback;
            }

            private static PointD[] GetPointArray(IDictionary<string, object> dict, string key)
            {
                IList list = GetList(dict, key);
                if (list == null) return null;
                var points = new List<PointD>();
                for (int i = 0; i < list.Count; i++)
                {
                    PointD pt;
                    if (TryParsePointValue(list[i], out pt))
                        points.Add(pt);
                }
                return points.ToArray();
            }

            private static bool TryParseEnum<TEnum>(string text, out TEnum value) where TEnum : struct
            {
                value = default(TEnum);
                if (String.IsNullOrWhiteSpace(text)) return false;
                string normalized = text.Trim().Replace("-", "").Replace("_", "").Replace(" ", "");
                string[] names = Enum.GetNames(typeof(TEnum));
                for (int i = 0; i < names.Length; i++)
                {
                    if (String.Equals(names[i], text.Trim(), StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(names[i], normalized, StringComparison.OrdinalIgnoreCase))
                    {
                        value = (TEnum)Enum.Parse(typeof(TEnum), names[i], true);
                        return true;
                    }
                }
                return false;
            }

            private static TEnum ParseEnum<TEnum>(string text, TEnum fallback) where TEnum : struct
            {
                TEnum parsed;
                return TryParseEnum<TEnum>(text, out parsed) ? parsed : fallback;
            }

            private static string QualifyTag(string tag, string plant, string defaultLocation)
            {
                if (String.IsNullOrWhiteSpace(tag)) return null;
                string trimmed = tag.Trim();
                if (trimmed.StartsWith("=", StringComparison.Ordinal))
                    return trimmed;
                if (trimmed.StartsWith("+", StringComparison.Ordinal))
                    return "=" + plant + trimmed;
                if (String.IsNullOrWhiteSpace(plant) || String.IsNullOrWhiteSpace(defaultLocation))
                    return trimmed;
                string cleanLoc = defaultLocation.Trim().TrimStart('+');
                string body = trimmed.StartsWith("-", StringComparison.Ordinal) ? trimmed.Substring(1) : trimmed;
                return "=" + plant + "+" + cleanLoc + "-" + body;
            }

            private static string ResolveRelativePath(string path, string baseDirectory)
            {
                if (String.IsNullOrWhiteSpace(path)) return null;
                string trimmed = path.Trim();
                if (trimmed.StartsWith("$(", StringComparison.Ordinal))
                    return trimmed;
                if (Path.IsPathRooted(trimmed))
                    return Path.GetFullPath(trimmed);
                if (!String.IsNullOrWhiteSpace(baseDirectory))
                    return Path.GetFullPath(Path.Combine(baseDirectory, trimmed));
                return Path.GetFullPath(trimmed);
            }

            private static string ResolveAssetPath(string path, ProjectDefaults defaults)
            {
                if (String.IsNullOrWhiteSpace(path)) return null;
                string trimmed = path.Trim();
                if (trimmed.StartsWith("$(", StringComparison.Ordinal) || Path.IsPathRooted(trimmed))
                    return trimmed;
                if (!String.IsNullOrWhiteSpace(defaults.MacroDirectory))
                {
                    string inMacro = Path.GetFullPath(Path.Combine(defaults.MacroDirectory, trimmed));
                    if (File.Exists(inMacro)) return inMacro;
                }
                return ResolveRelativePath(trimmed, defaults.BaseDirectory);
            }

            private static Page[] SafeProjectPages(Project project)
            {
                if (project == null || project.Pages == null) return new Page[0];
                return project.Pages.Where(p => p != null && p.IsValid).ToArray();
            }

            private static Page FindProjectPage(Project project, string pageRef)
            {
                if (project == null || String.IsNullOrWhiteSpace(pageRef)) return null;
                string needle = pageRef.Trim();
                Page[] pages = SafeProjectPages(project);
                for (int i = 0; i < pages.Length; i++)
                {
                    if (String.Equals(pages[i].Name, needle, StringComparison.OrdinalIgnoreCase))
                        return pages[i];
                }
                string suffix = needle.StartsWith("/", StringComparison.Ordinal) ? needle : "/" + needle;
                for (int i = 0; i < pages.Length; i++)
                {
                    string name = pages[i].Name ?? "";
                    if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                        return pages[i];
                }
                return null;
            }

            private static void RecordPage(Page page, List<string> order, HashSet<string> seen)
            {
                if (page == null || !page.IsValid) return;
                RecordPageName(page.Name, order, seen);
            }

            private static void RecordPages(IEnumerable<Page> pages, List<string> order, HashSet<string> seen)
            {
                if (pages == null) return;
                foreach (Page page in pages)
                    RecordPage(page, order, seen);
            }

            private static void RecordBlockPages(IEnumerable<CircuitBlockResult> blocks, List<string> order, HashSet<string> seen)
            {
                if (blocks == null) return;
                var pages = new List<Page>();
                foreach (CircuitBlockResult block in blocks)
                {
                    if (block == null) continue;
                    if (block.Functions != null)
                    {
                        for (int i = 0; i < block.Functions.Count; i++)
                            if (block.Functions[i] != null && block.Functions[i].Page != null)
                                pages.Add(block.Functions[i].Page);
                    }
                    if (block.Terminals != null)
                    {
                        for (int i = 0; i < block.Terminals.Count; i++)
                            if (block.Terminals[i] != null && block.Terminals[i].Page != null)
                                pages.Add(block.Terminals[i].Page);
                    }
                    if (block.Cables != null)
                    {
                        for (int i = 0; i < block.Cables.Count; i++)
                            if (block.Cables[i] != null && block.Cables[i].Page != null)
                                pages.Add(block.Cables[i].Page);
                    }
                    if (block.Interruptions != null)
                    {
                        for (int i = 0; i < block.Interruptions.Count; i++)
                            if (block.Interruptions[i] != null && block.Interruptions[i].Page != null)
                                pages.Add(block.Interruptions[i].Page);
                    }
                }
                RecordPages(pages, order, seen);
            }

            private static void RecordPageName(string name, List<string> order, HashSet<string> seen)
            {
                if (String.IsNullOrWhiteSpace(name)) return;
                if (seen.Add(name))
                    order.Add(name);
            }

            private static int CountCableCores(
                Project project,
                EplanApiToolkit.CableCoreMap coreMap,
                HashSet<string> beforePages)
            {
                int mapCount = 0;
                if (coreMap != null)
                {
                    FieldInfo entriesField = typeof(EplanApiToolkit.CableCoreMap).GetField(
                        "entries",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    if (entriesField != null)
                    {
                        var collection = entriesField.GetValue(coreMap) as ICollection;
                        if (collection != null)
                            mapCount = collection.Count;
                    }
                }

                int cdpCount = 0;
                Page[] pages = SafeProjectPages(project);
                for (int i = 0; i < pages.Length; i++)
                {
                    Page page = pages[i];
                    if (beforePages.Contains(page.Name ?? "")) continue;
                    if (page.Functions == null) continue;
                    foreach (Function fn in page.Functions)
                    {
                        var cdp = fn as ConnectionDefinitionPoint;
                        if (cdp == null || !cdp.IsValid) continue;
                        if (!String.IsNullOrWhiteSpace(cdp.Name))
                            cdpCount++;
                    }
                }
                return Math.Max(mapCount, cdpCount);
            }
        }
    }
}

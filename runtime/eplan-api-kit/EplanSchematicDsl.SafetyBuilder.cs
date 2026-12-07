using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum SafetyControllerKind
        {
            SafetyRelay,
            SafetyPlcModule
        }

        public sealed class SafetyEmergencyStopSpec
        {
            public string DeviceTag;
            public string Description;
            public string PartNumber;
            public string Location;
            public string[] Channel1Pins = new[] { "11", "12" };
            public string[] Channel2Pins = new[] { "21", "22" };
            public string[] TerminalsCh1;
            public string[] TerminalsCh2;
            public string[] AuxMonitorPins;
            public string AuxMonitorDiNet;
            public string AuxMonitorPositiveNet;
            public string CableTag;
            public string CableType;
            public string CablePartNumber;
        }

        public sealed class SafetyDoorSpec
        {
            public string DeviceTag;
            public string Description;
            public string PartNumber;
            public string Location;
            public string[] Channel1Pins = new[] { "11", "12" };
            public string[] Channel2Pins = new[] { "21", "22" };
            public string[] TerminalsCh1;
            public string[] TerminalsCh2;
            public bool HasGuardLock;
            public string[] LockCoilPins = new[] { "A1", "A2" };
            public string LockUnlockDoNet;
            public string LockCommonNet;
            public string[] LockFeedbackPins;
            public string LockFeedbackDiNet;
            public string CableTag;
            public string CableType;
            public string CablePartNumber;
        }

        public sealed class SafetyLightCurtainSpec
        {
            public string EmitterTag;
            public string ReceiverTag;
            public string Description;
            public string EmitterPartNumber;
            public string ReceiverPartNumber;
            public string Location;
            public string SupplyNet;
            public string ZeroNet;
            public string EarthNet;
            public string[] EmitterSupplyPins = new[] { "1", "3" };
            public string[] ReceiverSupplyPins = new[] { "1", "3" };
            public string Ossd1Pin = "OSSD1";
            public string Ossd2Pin = "OSSD2";
            public string Ossd1Net;
            public string Ossd2Net;
            public string PinEvidence;
            public string CableTag;
            public string CableType;
            public string CablePartNumber;
        }

        public sealed class SafetyEdmContactSpec
        {
            public string ContactorTag;
            public string Description;
            public string[] Pins = new[] { "21", "22" };
        }

        public sealed class SafetyOutputZoneSpec
        {
            public string ZoneName;
            public string[] Channel1OutputPins = new[] { "13", "14" };
            public string[] Channel2OutputPins = new[] { "23", "24" };
            public string OutputFeed1Net;
            public string OutputFeed2Net;
            public string Sto1Net;
            public string Sto2Net;
            public int TargetCount = 1;
            public string[] TargetDescriptions;
            public string Contactor1Tag;
            public string Contactor1Part;
            public string Contactor2Tag;
            public string Contactor2Part;
            public string[] Contactor1ContactPins;
            public string[] Contactor2ContactPins;
            public string[] Contactor1CoilPins;
            public string[] Contactor2CoilPins;
            public string CoilReturnNet;
        }

        public sealed class SafetyPlcChannelSpec
        {
            public string ChannelName;
            public string Plug;
            public string PinCh1;
            public string PinCh2;
            public string AddressCh1;
            public string AddressCh2;
            public string TestPulsePin1;
            public string TestPulsePin2;
            public bool IsOutput;
            public string NetCh1;
            public string NetCh2;
            public string Description;
        }

        public sealed class SafetySystemConfig
        {
            public string Plant;
            public string Location;
            public string FieldLocation = "f01";
            public string Frame;
            public int StartPageNumber = 600;
            public string PageTitlePrefix = "安全回路与安全矩阵";
            public SafetyControllerKind ControllerKind = SafetyControllerKind.SafetyRelay;
            public string ControllerTag;
            public string ControllerPartNumber;
            public string ControllerDescription;
            public string ControllerMacroPath;
            public int ControllerMacroVariant = 0;
            public string MacroDirectory;
            public bool AllowMacroFallback = true;
            public string[] RelayInputPins = new[] { "S11", "S12", "S21", "S22" };
            public string ChainNetPrefix;
            public string NoteTitle;
            public string[] NoteLines;
            public bool UseR05CompactLayout = true;
            public string SupplyNet;
            public string ZeroNet;
            public string[] SupplyPins = new[] { "A1", "A2" };
            public string StripTagPrefix;
            public string FeedTerminalPart;
            public string EarthTerminalPart;
            public SafetyEmergencyStopSpec[] EmergencyStops;
            public SafetyDoorSpec[] SafetyDoors;
            public SafetyLightCurtainSpec[] LightCurtains;
            public SafetyEdmContactSpec[] EdmContacts;
            public string ResetButtonTag;
            public string ResetButtonPart;
            public string[] ResetButtonPins = new[] { "13", "14" };
            public string[] ResetLoopPins = new[] { "S33", "S34" };
            public string[] AuxMonitorPins;
            public string AuxMonitorNet;
            public SafetyOutputZoneSpec[] OutputZones;
            public SafetyPlcChannelSpec[] PlcChannels;
            public PointD BottomLeft = new PointD(40, 44);
            public PointD TopRight = new PointD(400, 276);
            public double GridMm = 4;
            public int MaxInputStationsPerPage = 4;
            public int MaxOutputZonesPerPage = 2;
            public EplanApiToolkit.CableCoreMap CoreMap;
            public string PinEvidence;
            public string SafetyCategoryNote = "PL d / Cat. 3";
        }

        public sealed class SafetyPagePlan
        {
            public int PageNumber;
            public string Role;
            public string Title;
            public int StationCount;
            public int OutputZoneCount;
        }

        public sealed class SafetySystemResult
        {
            public Page[] Pages;
            public CircuitBlockResult[] Blocks;
            public SafetyPagePlan[] PagePlans;
            public TerminalStrip[] TerminalStrips;
            public Tuple<string, string>[] StoNetPairs;
        }

        /// <summary>
        /// Validates dual-channel safety integrity and plans compact or multi-page pagination
        /// for /600-/699 safety schematics without requiring an active EPLAN project.
        /// </summary>
        public static SafetyPagePlan[] PlanSafetyPagination(SafetySystemConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            return SafetyBuilderCore.PlanPagination(config);
        }

        /// <summary>
        /// Builds brand-agnostic multi-page IEC safety schematics covering E-stops, safety doors
        /// with optional guard locks, light curtains (OSSD1/OSSD2), EDM/Reset loops, safety relay
        /// or F-PLC (PLCC/PLCCP) controllers, and single-target or star-broadcast STO output zones.
        /// </summary>
        public static SafetySystemResult BuildSafetyPages(Project project, SafetySystemConfig config)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (config == null) throw new ArgumentNullException("config");
            return SafetyBuilderCore.Build(project, config);
        }

        private static class SafetyBuilderCore
        {
            private const double Tolerance = 0.001;
            private const string DefaultRelayCh1Send = "S11";
            private const string DefaultRelayCh1Recv = "S12";
            private const string DefaultRelayCh2Send = "S21";
            private const string DefaultRelayCh2Recv = "S22";
            private const string DefaultChainCh1FeedNet = "SAFETY_CH1_S11";
            private const string DefaultChainCh2FeedNet = "SAFETY_CH2_S21";
            private const string DefaultChainCh1ReturnNet = "SAFETY_CH1_IN";
            private const string DefaultChainCh2ReturnNet = "SAFETY_CH2_IN";

            private enum InputItemKind
            {
                EmergencyStop,
                SafetyDoor,
                LightCurtain
            }

            private sealed class InputItem
            {
                public InputItemKind Kind;
                public int SourceIndex;
                public int SlotWeight;
                public double WidthMm;
                public SafetyEmergencyStopSpec EStop;
                public SafetyDoorSpec Door;
                public SafetyLightCurtainSpec LightCurtain;
            }

            private sealed class PlannedPageDetail
            {
                public SafetyPagePlan PublicPlan;
                public List<InputItem> InputItems = new List<InputItem>();
                public List<SafetyOutputZoneSpec> OutputZones = new List<SafetyOutputZoneSpec>();
                public List<SafetyPlcChannelSpec> PlcInputs = new List<SafetyPlcChannelSpec>();
                public List<SafetyPlcChannelSpec> PlcOutputs = new List<SafetyPlcChannelSpec>();
                public bool IsPrimaryControllerPage;
                public int DryChainIndex = -1;
            }

            private sealed class ResolvedPlan
            {
                public double Grid;
                public double Left;
                public double Right;
                public double Bottom;
                public double Top;
                public SafetyEmergencyStopSpec[] EStops;
                public SafetyDoorSpec[] Doors;
                public SafetyLightCurtainSpec[] LightCurtains;
                public SafetyEdmContactSpec[] EdmContacts;
                public SafetyOutputZoneSpec[] OutputZones;
                public SafetyPlcChannelSpec[] PlcChannels;
                public List<PlannedPageDetail> Pages = new List<PlannedPageDetail>();
                public string ChainNetPrefix;
                public string ChainCh1FeedNet;
                public string ChainCh2FeedNet;
                public string ChainCh1ReturnNet;
                public string ChainCh2ReturnNet;
                public string EdmFallbackNet;
                public string[] RelayInputPins;
                public int DryChainPageCount;
                public int StripPageCount;
            }

            private static double SafetyEstimateTextWidthMm(string text, double textHeight)
            {
                if (String.IsNullOrWhiteSpace(text)) return 0.0;
                double maxW = 0.0;
                string[] lines = text.Split(new[] { '\n' });
                for (int l = 0; l < lines.Length; l++)
                {
                    string s = lines[l];
                    double w = 0.0;
                    for (int i = 0; i < s.Length; i++)
                        w += s[i] > 0x7F ? textHeight * 1.38 : textHeight * 0.74;
                    if (w > maxW) maxW = w;
                }
                return maxW;
            }

            private static string SafetyWrapTextToWidth(string text, double maxWidthMm, double textHeight, int maxLines, string continuationPrefix)
            {
                if (String.IsNullOrWhiteSpace(text)) return "";
                string trimmed = text.Trim();
                if (maxWidthMm <= 2.0 || SafetyEstimateTextWidthMm(trimmed, textHeight) <= maxWidthMm + Tolerance)
                    return trimmed;
                int limit = Math.Max(1, maxLines);
                string contPrefix = continuationPrefix ?? "";
                var lines = new List<string>();
                string remaining = trimmed;
                while (remaining.Length > 0 && lines.Count < limit)
                {
                    string prefix = lines.Count == 0 ? "" : contPrefix;
                    double budget = Math.Max(4.0, maxWidthMm - SafetyEstimateTextWidthMm(prefix, textHeight));
                    if (SafetyEstimateTextWidthMm(remaining, textHeight) <= budget + Tolerance)
                    {
                        lines.Add(prefix + remaining);
                        remaining = "";
                        break;
                    }
                    double acc = 0.0;
                    int fitEnd = 0;
                    int lastBreak = -1;
                    for (int i = 0; i < remaining.Length; i++)
                    {
                        char ch = remaining[i];
                        double cw = ch > 0x7F ? textHeight * 1.38 : textHeight * 0.74;
                        if (acc + cw > budget + Tolerance) break;
                        acc += cw;
                        fitEnd = i + 1;
                        if (ch == ' ' || ch == '/' || ch == '-' || ch == '·' || ch == '；' || ch == '，' || ch == ',' || ch == '、')
                            lastBreak = i + 1;
                        else if (ch > 0x7F)
                            lastBreak = i + 1;
                    }
                    if (fitEnd <= 0) fitEnd = 1;
                    if (lines.Count == limit - 1)
                    {
                        lines.Add(prefix + remaining.Substring(0, fitEnd).TrimEnd());
                        remaining = "";
                        break;
                    }
                    int splitAt = (lastBreak > 0 && lastBreak >= fitEnd / 2) ? lastBreak : fitEnd;
                    string chunk = remaining.Substring(0, splitAt).Trim();
                    if (chunk.Length == 0)
                    {
                        chunk = remaining.Substring(0, fitEnd).Trim();
                        splitAt = fitEnd;
                    }
                    lines.Add(prefix + chunk);
                    remaining = remaining.Substring(splitAt).TrimStart();
                }
                return String.Join("\n", lines.ToArray());
            }

            private static string[] ResolveRelayInputPins(SafetySystemConfig config)
            {
                if (config == null || config.RelayInputPins == null || config.RelayInputPins.Length == 0)
                    return new[] { DefaultRelayCh1Send, DefaultRelayCh1Recv, DefaultRelayCh2Send, DefaultRelayCh2Recv };
                if (config.RelayInputPins.Length != 4)
                    throw new ArgumentException("RelayInputPins must specify exactly 4 pin designations (CH1 send, CH1 recv, CH2 send, CH2 recv).", "RelayInputPins");
                var pins = new string[4];
                for (int i = 0; i < 4; i++)
                {
                    if (String.IsNullOrWhiteSpace(config.RelayInputPins[i]))
                        throw new ArgumentException("RelayInputPins cannot contain empty pin names.", "RelayInputPins");
                    pins[i] = config.RelayInputPins[i].Trim();
                }
                RequireDistinct(pins, "RelayInputPins must contain 4 strictly distinct pin designations.");
                return pins;
            }

            private static string SanitizeNetPrefixToken(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return "";
                string trimmed = raw.Trim();
                int dash = trimmed.LastIndexOf('-');
                if (dash >= 0 && dash + 1 < trimmed.Length)
                    trimmed = trimmed.Substring(dash + 1);
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < trimmed.Length; i++)
                {
                    char ch = trimmed[i];
                    if (Char.IsLetterOrDigit(ch) || ch == '_')
                        sb.Append(Char.ToUpperInvariant(ch));
                }
                return sb.ToString().Trim('_');
            }

            private static string ResolveChainNetPrefix(SafetySystemConfig config, bool forceUniqueFromController)
            {
                string raw = config == null ? "" : TrimOrEmpty(config.ChainNetPrefix);
                if (raw.Length > 0)
                {
                    if (String.Equals(raw, "AUTO", StringComparison.OrdinalIgnoreCase))
                    {
                        string tok = SanitizeNetPrefixToken(config.ControllerTag);
                        return tok.Length > 0 ? "SAFETY_" + tok : "SAFETY";
                    }
                    string cleaned = raw.TrimEnd('_');
                    return cleaned.Length > 0 ? cleaned : "SAFETY";
                }
                if (forceUniqueFromController)
                {
                    string tok = SanitizeNetPrefixToken(config == null ? "" : config.ControllerTag);
                    if (tok.Length > 0) return "SAFETY_" + tok;
                }
                return "SAFETY";
            }

            private static bool ProjectAlreadyHasDefaultSafetyChainNets(Project project)
            {
                if (project == null || project.Pages == null) return false;
                foreach (var pg in project.Pages)
                {
                    if (pg == null) continue;
                    var placements = pg.AllFirstLevelPlacements;
                    if (placements == null) continue;
                    foreach (var item in placements)
                    {
                        var ip = item as InterruptionPoint;
                        if (ip == null || !ip.IsValid || String.IsNullOrWhiteSpace(ip.Name)) continue;
                        string n = ip.Name.Trim();
                        if (n.StartsWith("SAFETY_CH1_", StringComparison.OrdinalIgnoreCase) ||
                            n.StartsWith("SAFETY_CH2_", StringComparison.OrdinalIgnoreCase) ||
                            String.Equals(n, "SAFETY_EDM_FB", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                return false;
            }

            private static bool IsFinite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static double Snap(double value, double grid)
            {
                return Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid;
            }

            private static double SnapUp(double value, double grid)
            {
                double ticks = value / grid;
                double rounded = Math.Round(ticks);
                if (Math.Abs(ticks - rounded) < 1e-9) return rounded * grid;
                return Math.Ceiling(ticks) * grid;
            }

            private static double SnapDown(double value, double grid)
            {
                double ticks = value / grid;
                double rounded = Math.Round(ticks);
                if (Math.Abs(ticks - rounded) < 1e-9) return rounded * grid;
                return Math.Floor(ticks) * grid;
            }

            private static string TrimOrEmpty(string value)
            {
                return String.IsNullOrWhiteSpace(value) ? "" : value.Trim();
            }

            private static string RequireText(string value, string paramName, string message)
            {
                if (String.IsNullOrWhiteSpace(value))
                    throw new ArgumentException(message, paramName);
                return value.Trim();
            }

            private static void CheckMalformedTag(string tag, string paramName)
            {
                if (!String.IsNullOrWhiteSpace(tag) && tag.Contains("+-"))
                    throw new ArgumentException("Malformed device tag containing empty location '+-': " + tag, paramName);
            }

            private static bool IsProtectiveName(string name)
            {
                if (String.IsNullOrWhiteSpace(name)) return false;
                return Regex.IsMatch(name,
                    @"(?:^|[^A-Z])(?:PEN|PE|GN[ /-]?YE|YE[ /-]?GN)(?:$|[^A-Z])|黄绿|绿黄|⏚",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            private static void RequireDistinct(IEnumerable<string> values, string message)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in values)
                {
                    if (String.IsNullOrWhiteSpace(raw))
                        throw new ArgumentException(message);
                    if (!seen.Add(raw.Trim()))
                        throw new ArgumentException(message);
                }
            }

            private static string[] RequirePinPair(string[] pins, string purpose)
            {
                if (pins == null || pins.Length != 2)
                    throw new ArgumentException("Expected exactly 2 distinct pins for " + purpose + ".");
                RequireDistinct(pins, "Pins for " + purpose + " must be non-empty and strictly distinct.");
                return new[] { pins[0].Trim(), pins[1].Trim() };
            }

            private static string[] CheckOptionalTerminals(string[] terminals, string purpose)
            {
                if (terminals == null || terminals.Length == 0) return null;
                if (terminals.Length != 2)
                    throw new ArgumentException("Expected exactly 2 terminal designations for " + purpose + ".");
                RequireDistinct(terminals, "Terminal designations for " + purpose + " must be non-empty and distinct.");
                foreach (string raw in terminals)
                {
                    string t = raw.Trim();
                    if (t.IndexOf(':') >= 0)
                        throw new ArgumentException("Terminal designation '" + t + "' for " + purpose + " must not contain ':'.");
                }
                return new[] { terminals[0].Trim(), terminals[1].Trim() };
            }

            private static AnyPropertyId MakeProperty(int id, short index)
            {
                var property = new AnyPropertyId();
                property.AsInt = id;
                if (index > 0) property.Index = index;
                return property;
            }

            private static string VisibleTag(string fullTag)
            {
                string trimmed = TrimOrEmpty(fullTag);
                if (trimmed.Length == 0) return "";
                int plus = trimmed.IndexOf('+');
                if (plus >= 0) return trimmed.Substring(plus);
                return trimmed;
            }

            private static PointD WorldPin(Function function, int index)
            {
                if (function == null || function.Pins == null || index < 0 || index >= function.Pins.Length)
                    throw new InvalidOperationException("The requested native symbol pin is unavailable.");
                PointD offset = function.Pins[index].Location;
                return new PointD(function.Location.X + offset.X, function.Location.Y + offset.Y);
            }

            private static void AlignPin(Function function, int pinIndex, PointD target)
            {
                PointD actual = WorldPin(function, pinIndex);
                function.Location = new PointD(
                    function.Location.X + target.X - actual.X,
                    function.Location.Y + target.Y - actual.Y);
            }

            private static void AlignVerticalTwoPin(Function function, double x, double upperPinY,
                string upperPinName, string lowerPinName, out PointD upperWorld, out PointD lowerWorld)
            {
                int pinLimit = function is Terminal ? Math.Min(2, function.Pins.Length) : function.Pins.Length;
                int upIndex = -1;
                int downIndex = -1;
                for (int i = 0; i < pinLimit; i++)
                {
                    if (function.Pins[i].Direction == PinBase.Directions.Up && upIndex < 0) upIndex = i;
                    else if (function.Pins[i].Direction == PinBase.Directions.Down && downIndex < 0) downIndex = i;
                }
                if (upIndex < 0 || downIndex < 0)
                    throw new InvalidOperationException("A vertical two-pin native symbol variant (Up/Down) is required.");
                if (Math.Abs(function.Pins[upIndex].Location.X - function.Pins[downIndex].Location.X) > Tolerance)
                    throw new InvalidOperationException("Vertical two-pin native symbol pins must share the same X axis.");
                AlignPin(function, upIndex, new PointD(x, upperPinY));
                if (!String.IsNullOrWhiteSpace(upperPinName))
                    function.Properties.FUNC_CONNECTIONDESIGNATION[upIndex + 1] = upperPinName;
                if (!String.IsNullOrWhiteSpace(lowerPinName))
                    function.Properties.FUNC_CONNECTIONDESIGNATION[downIndex + 1] = lowerPinName;
                if (!(function is Terminal))
                {
                    if (!function.UseLocalPropertyPlacements) function.SwitchLocalPropertyPlacements(true);
                    foreach (var label in function.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                        label.Remove();
                }
                upperWorld = WorldPin(function, upIndex);
                lowerWorld = WorldPin(function, downIndex);
            }

            private static System.Reflection.PropertyInfo FindScalarPropertySafe(Type type, string name)
            {
                if (type == null || String.IsNullOrEmpty(name)) return null;
                const System.Reflection.BindingFlags flags =
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.DeclaredOnly;
                for (Type t = type; t != null; t = t.BaseType)
                {
                    var props = t.GetProperties(flags);
                    for (int i = 0; i < props.Length; i++)
                    {
                        if (String.Equals(props[i].Name, name, StringComparison.Ordinal) &&
                            props[i].GetIndexParameters().Length == 0)
                            return props[i];
                    }
                }
                var allProps = type.GetProperties(
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                for (int i = 0; i < allProps.Length; i++)
                {
                    if (String.Equals(allProps[i].Name, name, StringComparison.Ordinal) &&
                        allProps[i].GetIndexParameters().Length == 0)
                        return allProps[i];
                }
                return null;
            }

            private static System.Reflection.FieldInfo FindFieldSafe(Type type, string name)
            {
                if (type == null || String.IsNullOrEmpty(name)) return null;
                const System.Reflection.BindingFlags flags =
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.DeclaredOnly;
                for (Type t = type; t != null; t = t.BaseType)
                {
                    var fld = t.GetField(name, flags);
                    if (fld != null) return fld;
                }
                return null;
            }

            private static System.Reflection.MethodInfo FindParameterlessMethodSafe(Type type, string name)
            {
                if (type == null || String.IsNullOrEmpty(name)) return null;
                const System.Reflection.BindingFlags flags =
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.DeclaredOnly;
                for (Type t = type; t != null; t = t.BaseType)
                {
                    var methods = t.GetMethods(flags);
                    for (int i = 0; i < methods.Length; i++)
                    {
                        if (String.Equals(methods[i].Name, name, StringComparison.Ordinal) &&
                            methods[i].GetParameters().Length == 0)
                            return methods[i];
                    }
                }
                return null;
            }

            private static bool HasArticleReference(Function function, string part)
            {
                if (function == null || String.IsNullOrWhiteSpace(part)) return false;
                try
                {
                    var prop = FindScalarPropertySafe(function.GetType(), "ArticleReferences");
                    if (prop != null)
                    {
                        var refs = prop.GetValue(function, null) as Array;
                        if (refs != null)
                        {
                            for (int i = 0; i < refs.Length; i++)
                            {
                                var r = refs.GetValue(i);
                                if (r == null) continue;
                                var pProp = FindScalarPropertySafe(r.GetType(), "PartNr");
                                string existing = pProp != null ? pProp.GetValue(r, null) as string : null;
                                if (!String.IsNullOrWhiteSpace(existing) &&
                                    String.Equals(existing.Trim(), part, StringComparison.OrdinalIgnoreCase))
                                    return true;
                            }
                        }
                    }
                }
                catch (BaseException) { }
                catch (System.Reflection.AmbiguousMatchException) { }
                catch (System.Reflection.TargetInvocationException) { }
                try
                {
                    string p1 = function.Properties.FUNC_ARTICLE_PARTNR[1];
                    if (!String.IsNullOrWhiteSpace(p1) &&
                        String.Equals(p1.Trim(), part, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (BaseException) { }
                catch (NullReferenceException) { }
                return false;
            }

            private static void AttachOptionalArticle(Function function, string partNumber, string variant)
            {
                if (function == null || String.IsNullOrWhiteSpace(partNumber)) return;
                string part = partNumber.Trim();
                if (HasArticleReference(function, part)) return;
                string ver = String.IsNullOrWhiteSpace(variant) ? "1" : variant.Trim();
                try { function.AddArticleReference(part, ver, 1); }
                catch (CannotAddArticleException)
                {
                    function.Properties.FUNC_ARTICLE_PARTNR[1] = part;
                    function.Properties.FUNC_ARTICLE_VARIANT[1] = ver;
                    function.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                }
            }

            private static Function PlaceBoxPin(Page page, CircuitBlockResult result, string deviceTag,
                string pinName, PointD boundaryPoint, bool facesUp)
            {
                var port = PlaceDevice(page, deviceTag, "SPECIAL", "DCP", facesUp ? 0 : 2, boundaryPoint,
                    pins: new[] { pinName }, main: false);
                if (port.Pins == null || port.Pins.Length != 1 ||
                    port.Pins[0].Direction != (facesUp ? PinBase.Directions.Up : PinBase.Directions.Down))
                    throw new InvalidOperationException("DCP variant does not face its assigned vertical wiring lane.");
                AlignPin(port, 0, boundaryPoint);
                port.SwitchLocalPropertyPlacements(true);
                foreach (var label in port.PropertyPlacements.ToArray())
                    label.IsVisible = false;
                PointD offset = port.Pins[0].Location;
                EplanApiToolkit.AppendProperty(port, MakeProperty(20022, 1),
                    new PointD(offset.X, offset.Y + (facesUp ? -5.2 : 5.4)), 1.45,
                    facesUp ? G.TextBase.JustificationType.TopCenter : G.TextBase.JustificationType.BottomCenter);
                result.Functions.Add(port);
                return port;
            }

            private static Function PlacePlcPin(Page page, CircuitBlockResult result, string plcTag,
                PointD pinAt, bool upper, string plug, string pin, short group, short kind,
                string address, string dataType, string description)
            {
                int variant = upper ? 0 : 2;
                var f = PlaceDevice(page, plcTag, "SPECIAL", "PLCCP", variant, pinAt, description, main: false);
                f.FunctionDefinition = new FunctionDefinition(page.Project,
                    Eplan.EplApi.Base.Enums.FunctionCategory.PLCTerminal, group, kind);
                if (f.Pins == null || f.Pins.Length != 1 ||
                    f.Pins[0].Direction != (upper ? PinBase.Directions.Up : PinBase.Directions.Down))
                    throw new InvalidOperationException("PLCCP variant must face its assigned wiring side.");
                AlignPin(f, 0, pinAt);
                if (!String.IsNullOrWhiteSpace(plug))
                    f.Properties.FUNC_PLCPLUG_DESIGNATION_MANUAL = plug.Trim();
                f.Properties.FUNC_CONNECTIONDESIGNATION[1] = pin.Trim();
                if (!String.IsNullOrWhiteSpace(address))
                    f.Properties.FUNC_PLCADDRESS = address.Trim();
                if (!String.IsNullOrWhiteSpace(dataType))
                    f.Properties.FUNC_PLCDATATYPE = dataType;
                f.SwitchLocalPropertyPlacements(true);
                foreach (var old in f.PropertyPlacements.ToArray())
                    old.IsVisible = false;

                PointD offset = f.Pins[0].Location;
                double row1Y = offset.Y + (upper ? -5.0 : 11.0);
                double row2Y = offset.Y + (upper ? -8.5 : 7.5);
                if (!String.IsNullOrWhiteSpace(plug))
                {
                    EplanApiToolkit.AppendProperty(f, Properties.Function.FUNC_PLCPLUG_DESIGNATION_MANUAL,
                        new PointD(offset.X - 1.0, row1Y), 1.35, G.TextBase.JustificationType.TopRight);
                    EplanApiToolkit.AppendProperty(f, MakeProperty(20022, 1),
                        new PointD(offset.X + 1.0, row1Y), 1.35, G.TextBase.JustificationType.TopLeft);
                }
                else
                {
                    EplanApiToolkit.AppendProperty(f, MakeProperty(20022, 1),
                        new PointD(offset.X, row1Y), 1.35, G.TextBase.JustificationType.TopCenter);
                }
                AnyPropertyId secondProp = !String.IsNullOrWhiteSpace(address)
                    ? (AnyPropertyId)Properties.Function.FUNC_PLCADDRESS
                    : (AnyPropertyId)Properties.Function.FUNC_TEXT;
                EplanApiToolkit.AppendProperty(f, secondProp,
                    new PointD(offset.X, row2Y), 1.35, G.TextBase.JustificationType.TopCenter);

                result.Functions.Add(f);
                return f;
            }

            private static PLC PlacePlcBox(Page page, CircuitBlockResult result, SafetySystemConfig config,
                double boxLeft, double boxBottom, double boxRight, double boxTop, bool isMain)
            {
                string tag = config.ControllerTag.Trim();
                string desc = String.IsNullOrWhiteSpace(config.ControllerDescription)
                    ? "安全 PLC 模块" : config.ControllerDescription.Trim();
                var plc = (PLC)PlaceDevice(page, tag, "SPECIAL", "PLCC", 0,
                    new PointD(boxLeft, boxTop), desc, null, main: isMain);
                plc.SetLogicalArea(new PointD(boxLeft, boxBottom), new PointD(boxRight, boxTop));
                if (isMain)
                {
                    if (!String.IsNullOrWhiteSpace(config.ControllerPartNumber))
                        AttachOptionalArticle(plc, config.ControllerPartNumber, "1");
                    else
                        MarkPending(plc, desc, new PointD(4, -6));
                }
                plc.VisibleName = VisibleTag(tag);
                if (plc.Name != tag) plc.Name = tag;
                plc.SwitchLocalPropertyPlacements(true);
                foreach (var old in plc.PropertyPlacements.ToArray())
                    old.IsVisible = false;

                double centerRelX = (boxRight - boxLeft) / 2.0;
                double boxHeight = boxTop - boxBottom;
                double titleRelY = -(boxHeight / 2.0 - 2.0);
                double subRelY = -(boxHeight / 2.0 + 2.5);
                EplanApiToolkit.AppendProperty(plc, MakeProperty(20010, 0),
                    new PointD(centerRelX, titleRelY), 2.0, G.TextBase.JustificationType.TopCenter);
                if (isMain && !String.IsNullOrWhiteSpace(config.ControllerPartNumber))
                {
                    AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                    partProp.Index = 1;
                    EplanApiToolkit.AppendProperty(plc, partProp,
                        new PointD(centerRelX, subRelY), 1.5, G.TextBase.JustificationType.TopCenter);
                }
                else
                {
                    EplanApiToolkit.AppendProperty(plc, Properties.Function.FUNC_TEXT,
                        new PointD(centerRelX, subRelY), 1.5, G.TextBase.JustificationType.TopCenter);
                }

                result.Functions.Add(plc);
                return plc;
            }

            private static BoxedDevice PlaceStyledDeviceBox(Page page, CircuitBlockResult result,
                string tag, double left, double bottom, double right, double top,
                string description, string partNumber, bool isMain)
            {
                var box = AddDeviceBox(page, tag, new PointD(left, bottom), new PointD(right, top),
                    description, null);
                box.IsMainFunction = isMain;
                if (isMain)
                {
                    if (!String.IsNullOrWhiteSpace(partNumber))
                        AttachOptionalArticle(box, partNumber, "1");
                    else
                        MarkPending(box, description, new PointD(3, -6));
                }
                box.VisibleName = VisibleTag(tag);
                if (box.Name != tag) box.Name = tag;
                box.SwitchLocalPropertyPlacements(true);
                foreach (var old in box.PropertyPlacements.ToArray())
                    old.IsVisible = false;

                double centerRelX = (left + right) / 2.0 - box.Location.X;
                double centerRelY = (bottom + top) / 2.0 - box.Location.Y;
                EplanApiToolkit.AppendProperty(box, MakeProperty(20010, 0),
                    new PointD(centerRelX, centerRelY + 2.5), 1.8, G.TextBase.JustificationType.TopCenter);
                if (!String.IsNullOrWhiteSpace(description))
                {
                    EplanApiToolkit.AppendProperty(box, Properties.Function.FUNC_TEXT,
                        new PointD(centerRelX, centerRelY - 1.5), 1.4, G.TextBase.JustificationType.TopCenter);
                }
                if (isMain && !String.IsNullOrWhiteSpace(partNumber))
                {
                    AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                    partProp.Index = 1;
                    EplanApiToolkit.AppendProperty(box, partProp,
                        new PointD(centerRelX, centerRelY - 5.0), 1.35, G.TextBase.JustificationType.TopCenter);
                }

                result.Functions.Add(box);
                return box;
            }

            private static void PlaceBoxedFieldZone(Page page, SafetySystemConfig config, string explicitLocation,
                double left, double bottom, double right, double top, string caption)
            {
                string plant = TrimOrEmpty(config.Plant);
                string loc = !String.IsNullOrWhiteSpace(explicitLocation)
                    ? explicitLocation.Trim()
                    : TrimOrEmpty(config.FieldLocation);
                var bl = new PointD(left, bottom);
                var tr = new PointD(right, top);
                if (plant.Length > 0 && loc.Length > 0)
                {
                    AddFieldLocationBox(page, plant, loc, bl, tr, caption);
                }
                else
                {
                    EplanApiToolkit.DashedRectC(page, bl, tr, 4, 0.18, 2.6, 1.6);
                    if (!String.IsNullOrWhiteSpace(caption))
                        AddZoneLabel(page, caption, new PointD(left + 2.0, top - 2.0), 1.6);
                }
            }

            private static void PlaceCableOverLanes(Page page, CircuitBlockResult result,
                SafetySystemConfig config, HashSet<string> placedCableTags,
                string cableTag, string cableType, string cablePartNumber, string description,
                double cableY, IList<Tuple<double, string>> laneCrossings)
            {
                if (String.IsNullOrWhiteSpace(cableTag) || laneCrossings == null || laneCrossings.Count == 0)
                    return;
                string tag = cableTag.Trim();
                var ordered = laneCrossings.OrderBy(item => item.Item1).ToArray();
                double startX = ordered[0].Item1 - config.GridMm;
                double endX = ordered[ordered.Length - 1].Item1 + config.GridMm;
                bool isMain = placedCableTags.Add(tag);
                string resolvedType = !String.IsNullOrWhiteSpace(cableType)
                    ? cableType.Trim()
                    : ordered.Length.ToString(CultureInfo.InvariantCulture) + " x 0.75 mm²";

                var crossings = new List<CableCoreCrossing>(ordered.Length);
                for (int i = 0; i < ordered.Length; i++)
                {
                    string coreId = !String.IsNullOrWhiteSpace(ordered[i].Item2)
                        ? ordered[i].Item2.Trim()
                        : (i + 1).ToString(CultureInfo.InvariantCulture);
                    crossings.Add(new CableCoreCrossing(new PointD(ordered[i].Item1, cableY), coreId));
                }

                var spec = new CableCrossingSpec
                {
                    FullTag = tag,
                    Start = new PointD(startX, cableY),
                    End = new PointD(endX, cableY),
                    IsMain = isMain,
                    CableType = isMain ? resolvedType : null,
                    WireCount = isMain ? ordered.Length : 0,
                    Description = isMain ? description : null,
                    PartNumber = isMain ? TrimOrEmpty(cablePartNumber) : null,
                    Crossings = crossings,
                    CoreMap = config.CoreMap
                };
                var cable = AddCableWithCores(page, spec);
                result.Cables.Add(cable);
            }

            private static string ResolveStripTag(SafetySystemConfig config, int pageNumber, int stripIndex, int totalStripPages)
            {
                string prefix = TrimOrEmpty(config.StripTagPrefix);
                if (prefix.Length == 0)
                {
                    string plant = TrimOrEmpty(config.Plant).TrimStart('=');
                    string loc = TrimOrEmpty(config.Location).TrimStart('+');
                    string pagePart = "X" + pageNumber.ToString(CultureInfo.InvariantCulture);
                    if (plant.Length > 0 && loc.Length > 0)
                        return "=" + plant + "+" + loc + "-" + pagePart;
                    if (loc.Length > 0)
                        return "+" + loc + "-" + pagePart;
                    return "-" + pagePart;
                }
                if (prefix.EndsWith("-", StringComparison.Ordinal))
                    return prefix + "X" + pageNumber.ToString(CultureInfo.InvariantCulture);
                if (totalStripPages <= 1)
                    return prefix;
                return prefix + (stripIndex + 1).ToString(CultureInfo.InvariantCulture);
            }

            private static bool ZoneHasContactors(SafetyOutputZoneSpec zone)
            {
                return zone != null &&
                    (!String.IsNullOrWhiteSpace(zone.Contactor1Tag) || !String.IsNullOrWhiteSpace(zone.Contactor2Tag));
            }

            private static bool ZoneMatchesPlcOutput(SafetyOutputZoneSpec zone, SafetyPlcChannelSpec ch)
            {
                if (zone == null || ch == null || !ch.IsOutput) return false;
                return String.Equals(TrimOrEmpty(zone.Sto1Net), TrimOrEmpty(ch.NetCh1), StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(TrimOrEmpty(zone.Sto2Net), TrimOrEmpty(ch.NetCh2), StringComparison.OrdinalIgnoreCase);
            }

            private static ResolvedPlan ValidateAndPrepare(SafetySystemConfig config)
            {
                if (config == null) throw new ArgumentNullException("config");
                if (!Enum.IsDefined(typeof(SafetyControllerKind), config.ControllerKind))
                    throw new ArgumentOutOfRangeException("ControllerKind");
                if (!IsFinite(config.GridMm) || config.GridMm <= 0)
                    throw new ArgumentOutOfRangeException("GridMm", "GridMm must be positive and finite.");
                if (config.StartPageNumber < 1)
                    throw new ArgumentOutOfRangeException("StartPageNumber", "StartPageNumber must be positive.");
                if (config.MaxInputStationsPerPage < 1)
                    throw new ArgumentOutOfRangeException("MaxInputStationsPerPage", "MaxInputStationsPerPage must be at least 1.");
                if (config.MaxOutputZonesPerPage < 1)
                    throw new ArgumentOutOfRangeException("MaxOutputZonesPerPage", "MaxOutputZonesPerPage must be at least 1.");

                RequireArea(config.BottomLeft, config.TopRight);
                double grid = config.GridMm;
                double left = SnapUp(config.BottomLeft.X, grid);
                double right = SnapDown(config.TopRight.X, grid);
                double bottom = SnapUp(config.BottomLeft.Y, grid);
                double top = SnapDown(config.TopRight.Y, grid);
                if (right - left < 160.0 || top - bottom < 140.0)
                    throw new ArgumentException("Usable drawing area must be at least 160 mm wide and 140 mm tall.");

                RequireText(config.PinEvidence, "PinEvidence",
                    "PinEvidence is required to prove manufacturer-verified dual-channel safety pinouts.");
                string controllerTag = RequireText(config.ControllerTag, "ControllerTag",
                    "ControllerTag is required.");
                CheckMalformedTag(controllerTag, "ControllerTag");
                CheckMalformedTag(config.StripTagPrefix, "StripTagPrefix");
                CheckMalformedTag(config.ResetButtonTag, "ResetButtonTag");

                string supplyNet = RequireText(config.SupplyNet, "SupplyNet", "SupplyNet is required.");
                string zeroNet = RequireText(config.ZeroNet, "ZeroNet", "ZeroNet is required.");
                RequireDistinct(new[] { supplyNet, zeroNet }, "SupplyNet and ZeroNet must be strictly distinct.");
                if (IsProtectiveName(supplyNet) || IsProtectiveName(zeroNet))
                    throw new ArgumentException("SupplyNet and ZeroNet must not use protective earth designations.");
                string[] supplyPins = RequirePinPair(config.SupplyPins, "Controller SupplyPins");

                var estops = config.EmergencyStops ?? new SafetyEmergencyStopSpec[0];
                var doors = config.SafetyDoors ?? new SafetyDoorSpec[0];
                var curtains = config.LightCurtains ?? new SafetyLightCurtainSpec[0];
                var edms = config.EdmContacts ?? new SafetyEdmContactSpec[0];
                var zones = config.OutputZones ?? new SafetyOutputZoneSpec[0];
                var plcChannels = config.PlcChannels ?? new SafetyPlcChannelSpec[0];

                int fdiCount = 0;
                if (config.ControllerKind == SafetyControllerKind.SafetyPlcModule)
                {
                    if (plcChannels.Length == 0)
                        throw new ArgumentException("SafetyPlcModule requires at least one entry in PlcChannels.", "PlcChannels");
                    fdiCount = plcChannels.Count(c => c != null && !c.IsOutput);
                }

                int totalSafetyInputs = estops.Length + doors.Length + curtains.Length + fdiCount;
                if (totalSafetyInputs < 1)
                    throw new ArgumentException(
                        "At least one safety input (EmergencyStop, SafetyDoor, LightCurtain, or F-DI PlcChannel) is required.");

                var uniqueDeviceTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                uniqueDeviceTags.Add(controllerTag);
                var inputAndControllerTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                inputAndControllerTags.Add(controllerTag);

                if (!String.IsNullOrWhiteSpace(config.ResetButtonTag))
                {
                    string resetTag = config.ResetButtonTag.Trim();
                    if (!uniqueDeviceTags.Add(resetTag))
                        throw new ArgumentException("Duplicate device tag: " + resetTag, "ResetButtonTag");
                    inputAndControllerTags.Add(resetTag);
                    RequirePinPair(config.ResetButtonPins, "ResetButtonPins");
                }

                // Track controller pins (for SafetyRelay) to forbid collisions between power, inputs, reset, aux, and direct outputs.
                var relayPins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string p in supplyPins) relayPins.Add(p);

                string[] relayInputPins = ResolveRelayInputPins(config);
                bool hasDryInputs = estops.Length > 0 || doors.Length > 0;
                if (config.ControllerKind == SafetyControllerKind.SafetyRelay)
                {
                    if (hasDryInputs)
                    {
                        foreach (string p in relayInputPins)
                            if (!relayPins.Add(p))
                                throw new ArgumentException("Safety relay pin collision on input pin: " + p);
                    }
                    if (!String.IsNullOrWhiteSpace(config.ResetButtonTag) || edms.Length > 0)
                    {
                        string[] resetLoop = RequirePinPair(config.ResetLoopPins, "ResetLoopPins");
                        foreach (string p in resetLoop)
                            if (!relayPins.Add(p))
                                throw new ArgumentException("Safety relay pin collision on ResetLoopPins: " + p);
                    }
                }

                // Validate Emergency Stops.
                for (int i = 0; i < estops.Length; i++)
                {
                    var s = estops[i];
                    if (s == null) throw new ArgumentException("EmergencyStops contains a null entry.");
                    string tag = RequireText(s.DeviceTag, "DeviceTag", "Each EmergencyStop requires a DeviceTag.");
                    CheckMalformedTag(tag, "DeviceTag");
                    CheckMalformedTag(s.CableTag, "CableTag");
                    if (!uniqueDeviceTags.Add(tag))
                        throw new ArgumentException("Duplicate safety device tag: " + tag);
                    inputAndControllerTags.Add(tag);

                    string[] ch1 = RequirePinPair(s.Channel1Pins, tag + " Channel1Pins");
                    string[] ch2 = RequirePinPair(s.Channel2Pins, tag + " Channel2Pins");
                    RequireDistinct(ch1.Concat(ch2),
                        "Emergency stop '" + tag + "' CH1 and CH2 pins must be strictly distinct (CH1 != CH2).");

                    string[] t1 = CheckOptionalTerminals(s.TerminalsCh1, tag + " TerminalsCh1");
                    string[] t2 = CheckOptionalTerminals(s.TerminalsCh2, tag + " TerminalsCh2");
                    if ((t1 == null) != (t2 == null))
                        throw new ArgumentException("Emergency stop '" + tag + "' must supply both TerminalsCh1 and TerminalsCh2, or omit both.");
                    if (t1 != null)
                        RequireDistinct(t1.Concat(t2),
                            "Emergency stop '" + tag + "' CH1 and CH2 terminal designations must be strictly distinct.");

                    if (s.AuxMonitorPins != null && s.AuxMonitorPins.Length > 0)
                    {
                        string[] aux = RequirePinPair(s.AuxMonitorPins, tag + " AuxMonitorPins");
                        RequireDistinct(ch1.Concat(ch2).Concat(aux),
                            "Emergency stop '" + tag + "' AuxMonitorPins must be distinct from CH1/CH2 pins.");
                        string auxDi = RequireText(s.AuxMonitorDiNet, "AuxMonitorDiNet",
                            "Emergency stop '" + tag + "' with AuxMonitorPins requires AuxMonitorDiNet.");
                        string auxPos = String.IsNullOrWhiteSpace(s.AuxMonitorPositiveNet)
                            ? supplyNet : s.AuxMonitorPositiveNet.Trim();
                        RequireDistinct(new[] { auxPos, auxDi, zeroNet },
                            "Emergency stop '" + tag + "' AuxMonitorDiNet must be distinct from supply and 0V.");
                    }
                }

                // Validate Safety Doors.
                for (int i = 0; i < doors.Length; i++)
                {
                    var d = doors[i];
                    if (d == null) throw new ArgumentException("SafetyDoors contains a null entry.");
                    string tag = RequireText(d.DeviceTag, "DeviceTag", "Each SafetyDoor requires a DeviceTag.");
                    CheckMalformedTag(tag, "DeviceTag");
                    CheckMalformedTag(d.CableTag, "CableTag");
                    if (!uniqueDeviceTags.Add(tag))
                        throw new ArgumentException("Duplicate safety device tag: " + tag);
                    inputAndControllerTags.Add(tag);

                    string[] ch1 = RequirePinPair(d.Channel1Pins, tag + " Channel1Pins");
                    string[] ch2 = RequirePinPair(d.Channel2Pins, tag + " Channel2Pins");
                    var doorPins = new List<string>();
                    doorPins.AddRange(ch1);
                    doorPins.AddRange(ch2);
                    RequireDistinct(doorPins,
                        "Safety door '" + tag + "' CH1 and CH2 pins must be strictly distinct (CH1 != CH2).");

                    string[] t1 = CheckOptionalTerminals(d.TerminalsCh1, tag + " TerminalsCh1");
                    string[] t2 = CheckOptionalTerminals(d.TerminalsCh2, tag + " TerminalsCh2");
                    if ((t1 == null) != (t2 == null))
                        throw new ArgumentException("Safety door '" + tag + "' must supply both TerminalsCh1 and TerminalsCh2, or omit both.");
                    if (t1 != null)
                        RequireDistinct(t1.Concat(t2),
                            "Safety door '" + tag + "' CH1 and CH2 terminal designations must be strictly distinct.");

                    if (d.HasGuardLock)
                    {
                        string[] coil = RequirePinPair(d.LockCoilPins, tag + " LockCoilPins");
                        doorPins.AddRange(coil);
                        RequireDistinct(doorPins,
                            "Safety door '" + tag + "' LockCoilPins must be distinct from CH1/CH2 pins.");
                        string unlockDo = RequireText(d.LockUnlockDoNet, "LockUnlockDoNet",
                            "Safety door '" + tag + "' with HasGuardLock requires LockUnlockDoNet.");
                        string lockCommon = String.IsNullOrWhiteSpace(d.LockCommonNet)
                            ? zeroNet : d.LockCommonNet.Trim();
                        RequireDistinct(new[] { unlockDo, lockCommon },
                            "Safety door '" + tag + "' LockUnlockDoNet and LockCommonNet must be distinct.");

                        if (d.LockFeedbackPins != null && d.LockFeedbackPins.Length > 0)
                        {
                            string[] fb = RequirePinPair(d.LockFeedbackPins, tag + " LockFeedbackPins");
                            doorPins.AddRange(fb);
                            RequireDistinct(doorPins,
                                "Safety door '" + tag + "' LockFeedbackPins must be distinct from CH1/CH2/LockCoil pins.");
                            string fbDi = RequireText(d.LockFeedbackDiNet, "LockFeedbackDiNet",
                                "Safety door '" + tag + "' with LockFeedbackPins requires LockFeedbackDiNet.");
                            RequireDistinct(new[] { unlockDo, lockCommon, fbDi, supplyNet },
                                "Safety door '" + tag + "' LockFeedbackDiNet must be distinct from lock coil and supply nets.");
                        }
                    }
                }

                // Validate Safety Light Curtains.
                var ossdNets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < curtains.Length; i++)
                {
                    var lc = curtains[i];
                    if (lc == null) throw new ArgumentException("LightCurtains contains a null entry.");
                    string emitter = RequireText(lc.EmitterTag, "EmitterTag", "Light curtain requires EmitterTag.");
                    string receiver = RequireText(lc.ReceiverTag, "ReceiverTag", "Light curtain requires ReceiverTag.");
                    CheckMalformedTag(emitter, "EmitterTag");
                    CheckMalformedTag(receiver, "ReceiverTag");
                    CheckMalformedTag(lc.CableTag, "CableTag");
                    RequireText(lc.PinEvidence, "PinEvidence",
                        "Light curtain '" + receiver + "' requires PinEvidence for OSSD1/OSSD2 and supply pins.");
                    if (!uniqueDeviceTags.Add(emitter))
                        throw new ArgumentException("Duplicate safety device tag: " + emitter);
                    if (!uniqueDeviceTags.Add(receiver))
                        throw new ArgumentException("Duplicate safety device tag: " + receiver);
                    inputAndControllerTags.Add(emitter);
                    inputAndControllerTags.Add(receiver);

                    string lcSupply = String.IsNullOrWhiteSpace(lc.SupplyNet) ? supplyNet : lc.SupplyNet.Trim();
                    string lcZero = String.IsNullOrWhiteSpace(lc.ZeroNet) ? zeroNet : lc.ZeroNet.Trim();
                    RequireDistinct(new[] { lcSupply, lcZero },
                        "Light curtain '" + receiver + "' SupplyNet and ZeroNet must be distinct.");

                    RequirePinPair(lc.EmitterSupplyPins, emitter + " EmitterSupplyPins");
                    string[] rxSup = RequirePinPair(lc.ReceiverSupplyPins, receiver + " ReceiverSupplyPins");
                    string ossd1Pin = RequireText(lc.Ossd1Pin, "Ossd1Pin", "Light curtain requires Ossd1Pin.");
                    string ossd2Pin = RequireText(lc.Ossd2Pin, "Ossd2Pin", "Light curtain requires Ossd2Pin.");
                    RequireDistinct(rxSup.Concat(new[] { ossd1Pin, ossd2Pin }),
                        "Light curtain '" + receiver + "' Ossd1Pin, Ossd2Pin and ReceiverSupplyPins must be strictly distinct.");

                    string ossd1Net = RequireText(lc.Ossd1Net, "Ossd1Net", "Light curtain requires Ossd1Net.");
                    string ossd2Net = RequireText(lc.Ossd2Net, "Ossd2Net", "Light curtain requires Ossd2Net.");
                    var lcNets = new List<string> { lcSupply, lcZero, ossd1Net, ossd2Net };
                    if (!String.IsNullOrWhiteSpace(lc.EarthNet)) lcNets.Add(lc.EarthNet.Trim());
                    RequireDistinct(lcNets,
                        "Light curtain '" + receiver + "' Ossd1Net and Ossd2Net must be strictly distinct from each other and power/PE nets.");

                    if (!ossdNets.Add(ossd1Net) || !ossdNets.Add(ossd2Net))
                        throw new ArgumentException("Duplicate OSSD net across light curtains: " + ossd1Net + " / " + ossd2Net);

                    if (config.ControllerKind == SafetyControllerKind.SafetyRelay)
                    {
                        string p1 = curtains.Length == 1 ? "OSSD1" : "LC" + (i + 1).ToString(CultureInfo.InvariantCulture) + "_1";
                        string p2 = curtains.Length == 1 ? "OSSD2" : "LC" + (i + 1).ToString(CultureInfo.InvariantCulture) + "_2";
                        if (!relayPins.Add(p1) || !relayPins.Add(p2))
                            throw new ArgumentException("Safety relay pin collision on light curtain input pins.");
                    }
                }

                // Validate EDM contacts.
                var edmPinsByDevice = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < edms.Length; i++)
                {
                    var edm = edms[i];
                    if (edm == null) throw new ArgumentException("EdmContacts contains a null entry.");
                    string tag = RequireText(edm.ContactorTag, "ContactorTag", "Each EDM contact requires ContactorTag.");
                    CheckMalformedTag(tag, "ContactorTag");
                    if (inputAndControllerTags.Contains(tag))
                        throw new ArgumentException("EDM ContactorTag '" + tag + "' must refer to an external monitored contactor, not the safety controller or input switch.");
                    string[] pins = RequirePinPair(edm.Pins, "EDM contact " + tag);
                    HashSet<string> used;
                    if (!edmPinsByDevice.TryGetValue(tag, out used))
                    {
                        used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        edmPinsByDevice[tag] = used;
                    }
                    foreach (string p in pins)
                        if (!used.Add(p))
                            throw new ArgumentException("Duplicate EDM contact pin '" + p + "' on device '" + tag + "'.");
                }

                // Validate Auxiliary Monitor.
                string auxMonitorNet = TrimOrEmpty(config.AuxMonitorNet);
                if (auxMonitorNet.Length > 0 || (config.AuxMonitorPins != null && config.AuxMonitorPins.Length > 0))
                {
                    RequireText(config.AuxMonitorNet, "AuxMonitorNet", "AuxMonitorNet is required when AuxMonitorPins is specified.");
                    string[] auxPins = RequirePinPair(config.AuxMonitorPins, "AuxMonitorPins");
                    RequireDistinct(new[] { supplyNet, zeroNet, auxMonitorNet },
                        "AuxMonitorNet must be distinct from SupplyNet and ZeroNet.");
                    if (config.ControllerKind == SafetyControllerKind.SafetyRelay)
                    {
                        foreach (string p in auxPins)
                            if (!relayPins.Add(p))
                                throw new ArgumentException("Safety relay pin collision on AuxMonitorPins: " + p);
                    }
                }

                // Validate Output Zones.
                var globalStoNets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var zoneContactorTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < zones.Length; i++)
                {
                    var z = zones[i];
                    if (z == null) throw new ArgumentException("OutputZones contains a null entry.");
                    string zoneName = RequireText(z.ZoneName, "ZoneName", "Each OutputZone requires ZoneName.");
                    if (z.TargetCount < 1)
                        throw new ArgumentException("OutputZone '" + zoneName + "' TargetCount must be >= 1.", "TargetCount");

                    string[] ch1Out = RequirePinPair(z.Channel1OutputPins, zoneName + " Channel1OutputPins");
                    string[] ch2Out = RequirePinPair(z.Channel2OutputPins, zoneName + " Channel2OutputPins");
                    RequireDistinct(ch1Out.Concat(ch2Out),
                        "OutputZone '" + zoneName + "' CH1 and CH2 output pins must be strictly distinct (CH1 != CH2).");

                    string sto1 = RequireText(z.Sto1Net, "Sto1Net", "OutputZone '" + zoneName + "' requires Sto1Net.");
                    string sto2 = RequireText(z.Sto2Net, "Sto2Net", "OutputZone '" + zoneName + "' requires Sto2Net.");
                    string feed1 = String.IsNullOrWhiteSpace(z.OutputFeed1Net) ? supplyNet : z.OutputFeed1Net.Trim();
                    string feed2 = String.IsNullOrWhiteSpace(z.OutputFeed2Net) ? supplyNet : z.OutputFeed2Net.Trim();
                    RequireDistinct(new[] { sto1, sto2 },
                        "OutputZone '" + zoneName + "' Sto1Net and Sto2Net must be strictly distinct (CH1 != CH2).");
                    if (String.Equals(sto1, feed1, StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(sto1, feed2, StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(sto1, zeroNet, StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(sto2, feed1, StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(sto2, feed2, StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(sto2, zeroNet, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("OutputZone '" + zoneName + "' STO nets must be independent from supply/feed/0V nets.");

                    if (auxMonitorNet.Length > 0 &&
                        (String.Equals(sto1, auxMonitorNet, StringComparison.OrdinalIgnoreCase) ||
                         String.Equals(sto2, auxMonitorNet, StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("OutputZone '" + zoneName + "' STO nets must be distinct from AuxMonitorNet.");

                    if (!globalStoNets.Add(sto1) || !globalStoNets.Add(sto2))
                        throw new ArgumentException("Duplicate STO net name across OutputZones: " + sto1 + " / " + sto2);

                    bool hasK1 = !String.IsNullOrWhiteSpace(z.Contactor1Tag);
                    bool hasK2 = !String.IsNullOrWhiteSpace(z.Contactor2Tag);
                    if (hasK1 != hasK2)
                        throw new ArgumentException("OutputZone '" + zoneName + "' redundant safety contactors require both Contactor1Tag and Contactor2Tag.");
                    if (hasK1)
                    {
                        string k1 = z.Contactor1Tag.Trim();
                        string k2 = z.Contactor2Tag.Trim();
                        CheckMalformedTag(k1, "Contactor1Tag");
                        CheckMalformedTag(k2, "Contactor2Tag");
                        RequireDistinct(new[] { k1, k2 },
                            "OutputZone '" + zoneName + "' redundant safety contactors Contactor1Tag and Contactor2Tag must be distinct.");
                        if (!uniqueDeviceTags.Add(k1) || !uniqueDeviceTags.Add(k2) ||
                            !zoneContactorTags.Add(k1) || !zoneContactorTags.Add(k2))
                            throw new ArgumentException("Duplicate safety contactor tag in OutputZone '" + zoneName + "': " + k1 + " / " + k2);
                        string coilRet = String.IsNullOrWhiteSpace(z.CoilReturnNet) ? zeroNet : z.CoilReturnNet.Trim();
                        RequireDistinct(new[] { sto1, sto2, coilRet },
                            "OutputZone '" + zoneName + "' CoilReturnNet must be distinct from Sto1Net and Sto2Net.");
                        if (z.Contactor1ContactPins != null && z.Contactor1ContactPins.Length > 0)
                            RequirePinPair(z.Contactor1ContactPins, zoneName + " Contactor1ContactPins");
                        if (z.Contactor2ContactPins != null && z.Contactor2ContactPins.Length > 0)
                            RequirePinPair(z.Contactor2ContactPins, zoneName + " Contactor2ContactPins");
                        if (z.Contactor1CoilPins != null && z.Contactor1CoilPins.Length > 0)
                            RequirePinPair(z.Contactor1CoilPins, zoneName + " Contactor1CoilPins");
                        if (z.Contactor2CoilPins != null && z.Contactor2CoilPins.Length > 0)
                            RequirePinPair(z.Contactor2CoilPins, zoneName + " Contactor2CoilPins");
                    }

                    // For SafetyRelay, reserve relay output contact pins whenever the relay directly switches the zone or drives contactors from a shared feed.
                    bool relayDrivesZoneDirectly = config.ControllerKind == SafetyControllerKind.SafetyRelay &&
                        (!hasK1 || String.Equals(feed1, feed2, StringComparison.OrdinalIgnoreCase));
                    if (relayDrivesZoneDirectly)
                    {
                        foreach (string p in ch1Out.Concat(ch2Out))
                            if (!relayPins.Add(p))
                                throw new ArgumentException("Safety relay output contact pin collision on pin '" + p + "' in zone '" + zoneName + "'.");
                    }
                }

                // Validate F-PLC Channels.
                if (config.ControllerKind == SafetyControllerKind.SafetyPlcModule)
                {
                    var plcPinKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var plcAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var plcOutputNets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var plcAllTestPulseKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string p in supplyPins) plcPinKeys.Add("|" + p);

                    for (int i = 0; i < plcChannels.Length; i++)
                    {
                        var ch = plcChannels[i];
                        if (ch == null) throw new ArgumentException("PlcChannels contains a null entry.");
                        string chName = RequireText(ch.ChannelName, "ChannelName", "Each SafetyPlcChannelSpec requires ChannelName.");
                        string plug = TrimOrEmpty(ch.Plug);
                        string pin1 = RequireText(ch.PinCh1, "PinCh1", "F-PLC channel '" + chName + "' requires PinCh1.");
                        string pin2 = RequireText(ch.PinCh2, "PinCh2", "F-PLC channel '" + chName + "' requires PinCh2.");
                        RequireDistinct(new[] { pin1, pin2 },
                            "F-PLC channel '" + chName + "' PinCh1 and PinCh2 must be strictly distinct (CH1 != CH2).");

                        string net1 = RequireText(ch.NetCh1, "NetCh1", "F-PLC channel '" + chName + "' requires NetCh1.");
                        string net2 = RequireText(ch.NetCh2, "NetCh2", "F-PLC channel '" + chName + "' requires NetCh2.");
                        RequireDistinct(new[] { net1, net2 },
                            "F-PLC channel '" + chName + "' NetCh1 and NetCh2 must be strictly distinct (CH1 != CH2).");

                        string key1 = plug + "|" + pin1;
                        string key2 = plug + "|" + pin2;
                        if (!plcPinKeys.Add(key1) || !plcPinKeys.Add(key2))
                            throw new ArgumentException("Duplicate F-PLC pin in channel '" + chName + "': " + pin1 + " / " + pin2);

                        string addr1 = TrimOrEmpty(ch.AddressCh1);
                        string addr2 = TrimOrEmpty(ch.AddressCh2);
                        if (addr1.Length > 0 && addr2.Length > 0)
                            RequireDistinct(new[] { addr1, addr2 },
                                "F-PLC channel '" + chName + "' AddressCh1 and AddressCh2 must be strictly distinct.");
                        if (addr1.Length > 0 && !plcAddresses.Add(addr1))
                            throw new ArgumentException("Duplicate F-PLC AddressCh1: " + addr1);
                        if (addr2.Length > 0 && !plcAddresses.Add(addr2))
                            throw new ArgumentException("Duplicate F-PLC AddressCh2: " + addr2);

                        string tp1 = TrimOrEmpty(ch.TestPulsePin1);
                        string tp2 = TrimOrEmpty(ch.TestPulsePin2);
                        if (tp1.Length > 0 && tp2.Length > 0)
                        {
                            RequireDistinct(new[] { tp1, tp2, pin1, pin2 },
                                "F-PLC channel '" + chName + "' TestPulsePin1/TestPulsePin2 must be distinct from each other and CH1/CH2 pins.");
                        }
                        else if (tp1.Length > 0)
                        {
                            RequireDistinct(new[] { tp1, pin1, pin2 },
                                "F-PLC channel '" + chName + "' TestPulsePin1 must be distinct from CH1/CH2 pins.");
                        }
                        else if (tp2.Length > 0)
                        {
                            RequireDistinct(new[] { tp2, pin1, pin2 },
                                "F-PLC channel '" + chName + "' TestPulsePin2 must be distinct from CH1/CH2 pins.");
                        }
                        if (tp1.Length > 0) plcAllTestPulseKeys.Add(plug + "|" + tp1);
                        if (tp2.Length > 0) plcAllTestPulseKeys.Add(plug + "|" + tp2);

                        if (ch.IsOutput)
                        {
                            if (!plcOutputNets.Add(net1) || !plcOutputNets.Add(net2))
                                throw new ArgumentException("Duplicate F-DO output net name: " + net1 + " / " + net2);
                        }
                    }

                    // Ensure no F-PLC test pulse pin collides with any signal channel pin.
                    foreach (string tpKey in plcAllTestPulseKeys)
                    {
                        if (plcPinKeys.Contains(tpKey))
                            throw new ArgumentException("F-PLC test pulse pin collides with a signal/supply pin: " + tpKey);
                    }
                }

                // Resolve cross-page chain net names cleanly without colliding across multi-zone safety controllers.
                string chainPrefix = ResolveChainNetPrefix(config, false);
                string ch1Feed = String.Equals(chainPrefix, "SAFETY", StringComparison.Ordinal)
                    ? DefaultChainCh1FeedNet : chainPrefix + "_CH1_S11";
                string ch2Feed = String.Equals(chainPrefix, "SAFETY", StringComparison.Ordinal)
                    ? DefaultChainCh2FeedNet : chainPrefix + "_CH2_S21";
                string ch1Return = String.Equals(chainPrefix, "SAFETY", StringComparison.Ordinal)
                    ? DefaultChainCh1ReturnNet : chainPrefix + "_CH1_IN";
                string ch2Return = String.Equals(chainPrefix, "SAFETY", StringComparison.Ordinal)
                    ? DefaultChainCh2ReturnNet : chainPrefix + "_CH2_IN";
                string edmFallback = chainPrefix + "_EDM_FB";
                if (config.ControllerKind == SafetyControllerKind.SafetyPlcModule)
                {
                    var firstFdi = plcChannels.FirstOrDefault(c => !c.IsOutput);
                    if (firstFdi != null)
                    {
                        ch1Return = firstFdi.NetCh1.Trim();
                        ch2Return = firstFdi.NetCh2.Trim();
                    }
                }

                return new ResolvedPlan
                {
                    Grid = grid,
                    Left = left,
                    Right = right,
                    Bottom = bottom,
                    Top = top,
                    EStops = estops,
                    Doors = doors,
                    LightCurtains = curtains,
                    EdmContacts = edms,
                    OutputZones = zones,
                    PlcChannels = plcChannels,
                    ChainNetPrefix = chainPrefix,
                    ChainCh1FeedNet = ch1Feed,
                    ChainCh2FeedNet = ch2Feed,
                    ChainCh1ReturnNet = ch1Return,
                    ChainCh2ReturnNet = ch2Return,
                    EdmFallbackNet = edmFallback,
                    RelayInputPins = relayInputPins
                };
            }

            private static double EstimateEStopWidth(SafetyEmergencyStopSpec s)
            {
                bool hasAux = s.AuxMonitorPins != null && s.AuxMonitorPins.Length == 2;
                return hasAux ? 64.0 : 48.0;
            }

            private static double EstimateDoorWidth(SafetyDoorSpec d)
            {
                if (!d.HasGuardLock) return 48.0;
                bool hasFb = d.LockFeedbackPins != null && d.LockFeedbackPins.Length == 2;
                return hasFb ? 76.0 : 64.0;
            }

            private static double EstimateLightCurtainWidth(SafetyLightCurtainSpec lc)
            {
                bool hasPe = !String.IsNullOrWhiteSpace(lc.EarthNet);
                return hasPe ? 132.0 : 112.0;
            }

            internal static SafetyPagePlan[] PlanPagination(SafetySystemConfig config)
            {
                return BuildPlan(config).Pages.Select(p => p.PublicPlan).ToArray();
            }

            private static ResolvedPlan BuildPlan(SafetySystemConfig config)
            {
                var plan = ValidateAndPrepare(config);
                string prefix = String.IsNullOrWhiteSpace(config.PageTitlePrefix)
                    ? "安全回路与安全矩阵" : config.PageTitlePrefix.Trim();
                int nextPage = config.StartPageNumber;
                int maxStations = config.MaxInputStationsPerPage;
                int maxZones = config.MaxOutputZonesPerPage;
                double usableInputWidth = (plan.Right - plan.Left) - 40.0;

                bool hasAuxOnEStops = plan.EStops.Any(e => e.AuxMonitorPins != null && e.AuxMonitorPins.Length == 2);
                bool hasZoneContactors = plan.OutputZones.Any(ZoneHasContactors);
                double requiredCombinedWidth = plan.EStops.Length * 48.0 + 160.0;
                bool canCombineCompact =
                    config.ControllerKind == SafetyControllerKind.SafetyRelay &&
                    plan.EStops.Length >= 1 &&
                    plan.EStops.Length <= 3 &&
                    plan.EStops.Length <= maxStations &&
                    plan.Doors.Length == 0 &&
                    plan.LightCurtains.Length == 0 &&
                    plan.OutputZones.Length <= Math.Min(2, maxZones) &&
                    !hasAuxOnEStops &&
                    !hasZoneContactors &&
                    plan.EdmContacts.Length <= 3 &&
                    (plan.Right - plan.Left) >= requiredCombinedWidth - Tolerance &&
                    (plan.Top - plan.Bottom) >= 200.0 - Tolerance;

                if (canCombineCompact)
                {
                    ValidatePageTerminalUniqueness(plan.EStops.Select(e => new InputItem
                    {
                        Kind = InputItemKind.EmergencyStop,
                        EStop = e
                    }).ToList(), nextPage);
                    var combined = new PlannedPageDetail
                    {
                        PublicPlan = new SafetyPagePlan
                        {
                            PageNumber = nextPage,
                            Role = "Combined",
                            Title = prefix,
                            StationCount = plan.EStops.Length,
                            OutputZoneCount = plan.OutputZones.Length
                        },
                        IsPrimaryControllerPage = true
                    };
                    for (int i = 0; i < plan.EStops.Length; i++)
                    {
                        combined.InputItems.Add(new InputItem
                        {
                            Kind = InputItemKind.EmergencyStop,
                            SourceIndex = i,
                            SlotWeight = 1,
                            WidthMm = EstimateEStopWidth(plan.EStops[i]),
                            EStop = plan.EStops[i]
                        });
                    }
                    combined.OutputZones.AddRange(plan.OutputZones);
                    plan.Pages.Add(combined);
                    plan.StripPageCount = plan.EStops.Any(e => e.TerminalsCh1 != null && e.TerminalsCh1.Length == 2) ? 1 : 0;
                    return plan;
                }

                // Multi-page (or F-PLC) pagination.
                var allInputs = new List<InputItem>();
                for (int i = 0; i < plan.EStops.Length; i++)
                {
                    allInputs.Add(new InputItem
                    {
                        Kind = InputItemKind.EmergencyStop,
                        SourceIndex = i,
                        SlotWeight = 1,
                        WidthMm = EstimateEStopWidth(plan.EStops[i]),
                        EStop = plan.EStops[i]
                    });
                }
                for (int i = 0; i < plan.Doors.Length; i++)
                {
                    allInputs.Add(new InputItem
                    {
                        Kind = InputItemKind.SafetyDoor,
                        SourceIndex = i,
                        SlotWeight = 1,
                        WidthMm = EstimateDoorWidth(plan.Doors[i]),
                        Door = plan.Doors[i]
                    });
                }
                for (int i = 0; i < plan.LightCurtains.Length; i++)
                {
                    allInputs.Add(new InputItem
                    {
                        Kind = InputItemKind.LightCurtain,
                        SourceIndex = i,
                        SlotWeight = 2,
                        WidthMm = EstimateLightCurtainWidth(plan.LightCurtains[i]),
                        LightCurtain = plan.LightCurtains[i]
                    });
                }

                // Pack field input items onto "Inputs" pages.
                var inputPages = new List<List<InputItem>>();
                if (allInputs.Count > 0)
                {
                    var current = new List<InputItem>();
                    int currentSlots = 0;
                    double currentWidth = 0.0;
                    const double gap = 16.0;
                    for (int i = 0; i < allInputs.Count; i++)
                    {
                        var item = allInputs[i];
                        bool fitsSlots = current.Count == 0 || (currentSlots + item.SlotWeight <= maxStations);
                        bool addsDryLcGap = item.Kind == InputItemKind.LightCurtain &&
                            current.Any(it => it.Kind != InputItemKind.LightCurtain) &&
                            !current.Any(it => it.Kind == InputItemKind.LightCurtain);
                        double nextWidth = current.Count == 0
                            ? item.WidthMm
                            : (currentWidth + gap + (addsDryLcGap ? 20.0 : 0.0) + item.WidthMm);
                        bool fitsWidth = current.Count == 0 || nextWidth <= usableInputWidth + Tolerance;
                        if (fitsSlots && fitsWidth)
                        {
                            current.Add(item);
                            currentSlots += item.SlotWeight;
                            currentWidth = nextWidth;
                        }
                        else
                        {
                            inputPages.Add(current);
                            current = new List<InputItem> { item };
                            currentSlots = item.SlotWeight;
                            currentWidth = item.WidthMm;
                        }
                    }
                    if (current.Count > 0) inputPages.Add(current);
                }

                int dryChainCounter = 0;
                int stripPages = 0;
                for (int p = 0; p < inputPages.Count; p++)
                {
                    var items = inputPages[p];
                    ValidatePageTerminalUniqueness(items, nextPage);
                    bool hasDry = items.Any(it => it.Kind == InputItemKind.EmergencyStop || it.Kind == InputItemKind.SafetyDoor);
                    bool hasTerms = items.Any(it =>
                        it.Kind == InputItemKind.LightCurtain ||
                        (it.EStop != null && it.EStop.TerminalsCh1 != null && it.EStop.TerminalsCh1.Length == 2) ||
                        (it.Door != null && it.Door.TerminalsCh1 != null && it.Door.TerminalsCh1.Length == 2));
                    if (hasTerms) stripPages++;

                    string inputSuffix = inputPages.Count == 1
                        ? " - 安全输入回路"
                        : " - 安全输入回路 (" + (p + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                          inputPages.Count.ToString(CultureInfo.InvariantCulture) + ")";
                    var detail = new PlannedPageDetail
                    {
                        PublicPlan = new SafetyPagePlan
                        {
                            PageNumber = nextPage++,
                            Role = "Inputs",
                            Title = prefix + inputSuffix,
                            StationCount = items.Count,
                            OutputZoneCount = 0
                        },
                        InputItems = items,
                        DryChainIndex = hasDry ? dryChainCounter++ : -1
                    };
                    plan.Pages.Add(detail);
                }
                plan.DryChainPageCount = dryChainCounter;
                plan.StripPageCount = stripPages;

                // Controller + Primary Outputs page(s).
                if (config.ControllerKind == SafetyControllerKind.SafetyRelay)
                {
                    bool hasAux = !String.IsNullOrWhiteSpace(config.AuxMonitorNet) &&
                                  config.AuxMonitorPins != null && config.AuxMonitorPins.Length == 2;
                    double availableLowerWidth = (plan.Right - plan.Left) - 24.0 - 84.0 - 12.0 - (hasAux ? 28.0 : 0.0);
                    int primaryCap = ComputeFittingZoneCount(plan.OutputZones, 0, maxZones, availableLowerWidth);
                    var primaryZones = plan.OutputZones.Take(primaryCap).ToList();
                    var overflowZones = plan.OutputZones.Skip(primaryCap).ToList();
                    var ctrlDetail = new PlannedPageDetail
                    {
                        PublicPlan = new SafetyPagePlan
                        {
                            PageNumber = nextPage++,
                            Role = "ControllerAndOutputs",
                            Title = prefix + " - 安全继电器与输出矩阵",
                            StationCount = 0,
                            OutputZoneCount = primaryZones.Count
                        },
                        OutputZones = primaryZones,
                        IsPrimaryControllerPage = true
                    };
                    plan.Pages.Add(ctrlDetail);

                    AddOverflowZonePages(plan, prefix, overflowZones, maxZones, ref nextPage);
                }
                else
                {
                    var fdiAll = plan.PlcChannels.Where(c => !c.IsOutput).ToArray();
                    var fdoAll = plan.PlcChannels.Where(c => c.IsOutput).ToArray();
                    int maxPlcPairsPerSide = Math.Max(2, (int)Math.Floor((plan.Right - plan.Left - 96.0) / 40.0));
                    maxPlcPairsPerSide = Math.Min(maxPlcPairsPerSide, 4);

                    int plcPageCount = Math.Max(1, Math.Max(
                        (fdiAll.Length + maxPlcPairsPerSide - 1) / maxPlcPairsPerSide,
                        (fdoAll.Length + maxPlcPairsPerSide - 1) / maxPlcPairsPerSide));

                    // Split zones: zones that directly annotate an F-DO channel vs separate contactor/STO zones.
                    var matchedZones = new List<SafetyOutputZoneSpec>();
                    var separateZones = new List<SafetyOutputZoneSpec>();
                    for (int i = 0; i < plan.OutputZones.Length; i++)
                    {
                        var z = plan.OutputZones[i];
                        bool matched = !ZoneHasContactors(z) && fdoAll.Any(ch => ZoneMatchesPlcOutput(z, ch));
                        if (matched) matchedZones.Add(z);
                        else separateZones.Add(z);
                    }

                    // Primary PLC controller pages host the F-DI/F-DO module and matched STO zones.
                    var primarySeparateZones = new List<SafetyOutputZoneSpec>();
                    var overflowZones = new List<SafetyOutputZoneSpec>();
                    if (separateZones.Count > 0)
                    {
                        // If there are no contactor zones and only 1 page of F-PLC with room, or overflow cleanly.
                        int inlineCap = (!separateZones.Any(ZoneHasContactors) && fdoAll.Length <= 2)
                            ? Math.Min(1, maxZones) : 0;
                        primarySeparateZones.AddRange(separateZones.Take(inlineCap));
                        overflowZones.AddRange(separateZones.Skip(inlineCap));
                    }

                    for (int p = 0; p < plcPageCount; p++)
                    {
                        var fdiSlice = fdiAll.Skip(p * maxPlcPairsPerSide).Take(maxPlcPairsPerSide).ToList();
                        var fdoSlice = fdoAll.Skip(p * maxPlcPairsPerSide).Take(maxPlcPairsPerSide).ToList();
                        var sliceZones = new List<SafetyOutputZoneSpec>();
                        foreach (var z in matchedZones)
                        {
                            if (fdoSlice.Any(ch => ZoneMatchesPlcOutput(z, ch)))
                                sliceZones.Add(z);
                        }
                        if (p == 0) sliceZones.AddRange(primarySeparateZones);

                        string plcSuffix = plcPageCount == 1
                            ? " - 安全 PLC 模块"
                            : " - 安全 PLC 模块 (" + (p + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                              plcPageCount.ToString(CultureInfo.InvariantCulture) + ")";
                        var ctrlDetail = new PlannedPageDetail
                        {
                            PublicPlan = new SafetyPagePlan
                            {
                                PageNumber = nextPage++,
                                Role = "ControllerAndOutputs",
                                Title = prefix + plcSuffix,
                                StationCount = inputPages.Count == 0 ? fdiSlice.Count : 0,
                                OutputZoneCount = sliceZones.Count
                            },
                            PlcInputs = fdiSlice,
                            PlcOutputs = fdoSlice,
                            OutputZones = sliceZones,
                            IsPrimaryControllerPage = p == 0
                        };
                        plan.Pages.Add(ctrlDetail);
                    }

                    AddOverflowZonePages(plan, prefix, overflowZones, maxZones, ref nextPage);
                }

                return plan;
            }

            private static void ValidatePageTerminalUniqueness(List<InputItem> items, int pageNumber)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    string[] t1 = it.EStop != null ? it.EStop.TerminalsCh1 : (it.Door != null ? it.Door.TerminalsCh1 : null);
                    string[] t2 = it.EStop != null ? it.EStop.TerminalsCh2 : (it.Door != null ? it.Door.TerminalsCh2 : null);
                    if (t1 == null || t2 == null) continue;
                    foreach (string raw in t1.Concat(t2))
                    {
                        string num = raw.Trim();
                        if (!seen.Add(num))
                            throw new ArgumentException("Duplicate terminal designation '" + num +
                                "' on safety page /" + pageNumber.ToString(CultureInfo.InvariantCulture) + ".");
                    }
                }
            }

            private static int ComputeFittingZoneCount(IList<SafetyOutputZoneSpec> zones, int startIndex,
                int maxZones, double availableWidth)
            {
                if (zones == null || startIndex >= zones.Count) return 0;
                int count = 0;
                double used = 0.0;
                for (int i = startIndex; i < zones.Count && count < maxZones; i++)
                {
                    double w = ZoneHasContactors(zones[i]) ? 84.0 : 48.0;
                    if (count == 0 || used + w <= availableWidth + Tolerance)
                    {
                        used += w;
                        count++;
                    }
                    else
                    {
                        break;
                    }
                }
                return count;
            }

            private static void AddOverflowZonePages(ResolvedPlan plan, string prefix,
                List<SafetyOutputZoneSpec> overflowZones, int maxZones, ref int nextPage)
            {
                if (overflowZones == null || overflowZones.Count == 0) return;
                double availableWidth = (plan.Right - plan.Left) - 32.0;
                var slices = new List<List<SafetyOutputZoneSpec>>();
                int cursor = 0;
                while (cursor < overflowZones.Count)
                {
                    int take = Math.Max(1, ComputeFittingZoneCount(overflowZones, cursor, maxZones, availableWidth));
                    slices.Add(overflowZones.Skip(cursor).Take(take).ToList());
                    cursor += take;
                }
                for (int i = 0; i < slices.Count; i++)
                {
                    var slice = slices[i];
                    string suffix = slices.Count == 1
                        ? " - 安全输出扩展"
                        : " - 安全输出扩展 (" + (i + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                          slices.Count.ToString(CultureInfo.InvariantCulture) + ")";
                    plan.Pages.Add(new PlannedPageDetail
                    {
                        PublicPlan = new SafetyPagePlan
                        {
                            PageNumber = nextPage++,
                            Role = "OutputExpansion",
                            Title = prefix + suffix,
                            StationCount = 0,
                            OutputZoneCount = slice.Count
                        },
                        OutputZones = slice
                    });
                }
            }

            internal static SafetySystemResult Build(Project project, SafetySystemConfig config)
            {
                var plan = BuildPlan(config);
                // Prevent global cross-zone net shorts when a second safety controller is built on the same project
                // without an explicit ChainNetPrefix.
                if (String.IsNullOrWhiteSpace(config.ChainNetPrefix) && ProjectAlreadyHasDefaultSafetyChainNets(project))
                {
                    string scopedPrefix = ResolveChainNetPrefix(config, true);
                    if (!String.Equals(scopedPrefix, plan.ChainNetPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        plan.ChainNetPrefix = scopedPrefix;
                        plan.ChainCh1FeedNet = scopedPrefix + "_CH1_S11";
                        plan.ChainCh2FeedNet = scopedPrefix + "_CH2_S21";
                        if (config.ControllerKind != SafetyControllerKind.SafetyPlcModule ||
                            !plan.PlcChannels.Any(c => !c.IsOutput))
                        {
                            plan.ChainCh1ReturnNet = scopedPrefix + "_CH1_IN";
                            plan.ChainCh2ReturnNet = scopedPrefix + "_CH2_IN";
                        }
                        plan.EdmFallbackNet = scopedPrefix + "_EDM_FB";
                    }
                }
                var pages = new List<Page>(plan.Pages.Count);
                var blocks = new List<CircuitBlockResult>(plan.Pages.Count);
                var strips = new List<TerminalStrip>();
                var placedCableTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int stripIndex = 0;

                for (int i = 0; i < plan.Pages.Count; i++)
                {
                    var detail = plan.Pages[i];
                    var page = CreatePage(project, config.Plant, config.Location,
                        detail.PublicPlan.PageNumber.ToString(CultureInfo.InvariantCulture),
                        detail.PublicPlan.Title,
                        DocumentTypeManager.DocumentType.Circuit,
                        config.Frame);
                    pages.Add(page);

                    CircuitBlockResult block;
                    if (detail.PublicPlan.Role == "Combined")
                    {
                        block = DrawCombinedPage(page, config, plan, detail, placedCableTags, strips, ref stripIndex);
                    }
                    else if (detail.PublicPlan.Role == "Inputs")
                    {
                        block = DrawInputsPage(page, config, plan, detail, placedCableTags, strips, ref stripIndex);
                    }
                    else if (detail.PublicPlan.Role == "ControllerAndOutputs")
                    {
                        block = config.ControllerKind == SafetyControllerKind.SafetyRelay
                            ? DrawRelayControllerPage(page, config, plan, detail)
                            : DrawPlcControllerPage(page, config, plan, detail);
                    }
                    else
                    {
                        block = DrawOutputExpansionPage(page, config, plan, detail);
                    }
                    blocks.Add(block);
                }

                // Collect unique STO net pairs.
                var stoPairs = new List<Tuple<string, string>>();
                var seenPairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var z in plan.OutputZones)
                {
                    string n1 = z.Sto1Net.Trim();
                    string n2 = z.Sto2Net.Trim();
                    if (seenPairs.Add(n1 + "\u001f" + n2))
                        stoPairs.Add(Tuple.Create(n1, n2));
                }
                if (config.ControllerKind == SafetyControllerKind.SafetyPlcModule)
                {
                    foreach (var ch in plan.PlcChannels.Where(c => c.IsOutput))
                    {
                        string n1 = ch.NetCh1.Trim();
                        string n2 = ch.NetCh2.Trim();
                        if (seenPairs.Add(n1 + "\u001f" + n2))
                            stoPairs.Add(Tuple.Create(n1, n2));
                    }
                }

                return new SafetySystemResult
                {
                    Pages = pages.ToArray(),
                    Blocks = blocks.ToArray(),
                    PagePlans = plan.Pages.Select(p => p.PublicPlan).ToArray(),
                    TerminalStrips = strips.ToArray(),
                    StoNetPairs = stoPairs.ToArray()
                };
            }

            private static void SetTextColor(G.Text text, short colorId)
            {
                if (text == null) return;
                var p = text.Pen;
                text.Pen = new G.Pen(colorId, p.StyleId, 1.0, p.Width, p.LineEndType);
            }

            private static string SafeArticleMacroProp(object propObj)
            {
                if (propObj == null) return "";
                try
                {
                    var isEmptyProp = FindScalarPropertySafe(propObj.GetType(), "IsEmpty");
                    if (isEmptyProp != null && isEmptyProp.CanRead && isEmptyProp.PropertyType == typeof(bool) &&
                        (bool)isEmptyProp.GetValue(propObj, null))
                        return "";
                    string raw = propObj.ToString();
                    return String.IsNullOrWhiteSpace(raw) ? "" : raw.Trim();
                }
                catch (BaseException) { return ""; }
                catch (NullReferenceException) { return ""; }
                catch (System.Reflection.AmbiguousMatchException) { return ""; }
                catch (System.Reflection.TargetInvocationException) { return ""; }
            }

            private static string[] SafeArticleMacroPaths(Article article)
            {
                var found = new List<string>();
                if (article == null || !article.IsValid) return found.ToArray();
                try
                {
                    string m1 = SafeArticleMacroProp(article.Properties.ARTICLE_MACRO);
                    if (m1.Length > 0) found.Add(m1);
                }
                catch (BaseException) { }
                catch (NullReferenceException) { }
                catch (System.Reflection.AmbiguousMatchException) { }
                try
                {
                    var props = article.Properties;
                    if (props != null)
                    {
                        var grpProp = FindScalarPropertySafe(props.GetType(), "ARTICLE_GROUPSYMBOLMACRO");
                        object grpObj = grpProp != null && grpProp.CanRead ? grpProp.GetValue(props, null) : null;
                        if (grpObj == null)
                        {
                            var grpField = FindFieldSafe(props.GetType(), "ARTICLE_GROUPSYMBOLMACRO");
                            if (grpField != null) grpObj = grpField.GetValue(props);
                        }
                        string m2 = SafeArticleMacroProp(grpObj);
                        if (m2.Length > 0 && !found.Contains(m2, StringComparer.OrdinalIgnoreCase))
                            found.Add(m2);
                    }
                }
                catch (BaseException) { }
                catch (NullReferenceException) { }
                catch (System.Reflection.AmbiguousMatchException) { }
                catch (System.Reflection.TargetInvocationException) { }
                return found.ToArray();
            }

            private static string ResolveSingleSafetyMacroFile(string raw, string macroDirectory)
            {
                if (String.IsNullOrWhiteSpace(raw)) return null;
                try
                {
                    string trimmed = raw.Trim();
                    string substituted = trimmed;
                    try { substituted = PathMap.SubstitutePath(trimmed); }
                    catch (BaseException) { substituted = trimmed; }
                    if (String.IsNullOrWhiteSpace(substituted)) substituted = trimmed;

                    if (Path.IsPathRooted(substituted))
                    {
                        string rooted = Path.GetFullPath(substituted);
                        if (File.Exists(rooted)) return rooted;
                    }
                    else
                    {
                        string mdRoot = "$(MD_MACROS)";
                        try { mdRoot = PathMap.SubstitutePath("$(MD_MACROS)"); }
                        catch (BaseException) { mdRoot = "$(MD_MACROS)"; }
                        if (!String.IsNullOrWhiteSpace(mdRoot) &&
                            !String.Equals(mdRoot, "$(MD_MACROS)", StringComparison.OrdinalIgnoreCase))
                        {
                            string underMd = Path.GetFullPath(Path.Combine(mdRoot, substituted));
                            if (File.Exists(underMd)) return underMd;
                        }
                    }

                    if (!String.IsNullOrWhiteSpace(macroDirectory))
                    {
                        string dir = Path.GetFullPath(macroDirectory.Trim());
                        if (Directory.Exists(dir))
                        {
                            string cleanRel = substituted;
                            const string mdPrefix = "$(MD_MACROS)";
                            if (cleanRel.StartsWith(mdPrefix, StringComparison.OrdinalIgnoreCase))
                                cleanRel = cleanRel.Substring(mdPrefix.Length).TrimStart('\\', '/');
                            if (!Path.IsPathRooted(cleanRel))
                            {
                                string underDir = Path.GetFullPath(Path.Combine(dir, cleanRel));
                                if (File.Exists(underDir)) return underDir;
                            }
                            string fileName = Path.GetFileName(cleanRel);
                            if (!String.IsNullOrWhiteSpace(fileName))
                            {
                                string flatCand = Path.GetFullPath(Path.Combine(dir, fileName));
                                if (File.Exists(flatCand)) return flatCand;
                                string[] recursive = Directory.GetFiles(dir, fileName, SearchOption.AllDirectories);
                                if (recursive != null && recursive.Length > 0)
                                    return Path.GetFullPath(recursive[0]);
                            }
                        }
                    }

                    if (File.Exists(trimmed))
                        return Path.GetFullPath(trimmed);
                }
                catch (BaseException) { return null; }
                catch (ArgumentException) { return null; }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
                return null;
            }

            private static string[] ResolveSafetyMacroCandidates(Project project, SafetySystemConfig config)
            {
                var paths = new List<string>();
                if (!String.IsNullOrWhiteSpace(config.ControllerMacroPath))
                {
                    string explicitResolved = ResolveSingleSafetyMacroFile(config.ControllerMacroPath, config.MacroDirectory);
                    if (!String.IsNullOrWhiteSpace(explicitResolved) && !paths.Contains(explicitResolved, StringComparer.OrdinalIgnoreCase))
                        paths.Add(explicitResolved);
                }
                if (project != null && !String.IsNullOrWhiteSpace(config.ControllerPartNumber))
                {
                    var matchingArts = EplanProjectCli.SafeProjectArticles(project).Where(a =>
                        a != null && a.IsValid &&
                        String.Equals(a.PartNr, config.ControllerPartNumber.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
                    for (int a = 0; a < matchingArts.Length; a++)
                    {
                        string[] raws = SafeArticleMacroPaths(matchingArts[a]);
                        for (int r = 0; r < raws.Length; r++)
                        {
                            string resolved = ResolveSingleSafetyMacroFile(raws[r], config.MacroDirectory);
                            if (!String.IsNullOrWhiteSpace(resolved) && !paths.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                                paths.Add(resolved);
                        }
                    }
                }
                return paths.ToArray();
            }

            private sealed class InsertedSafetyMacroInfo
            {
                public Function Host;
                public double BodyLeft;
                public double BodyBottom;
                public double BodyRight;
                public double BodyTop;
                public HashSet<string> PriorIds;
                public Function[] AddedFuncs;
                public readonly Dictionary<string, PointD> PinCoords =
                    new Dictionary<string, PointD>(StringComparer.OrdinalIgnoreCase);
                public readonly Dictionary<string, PinBase.Directions> PinDirs =
                    new Dictionary<string, PinBase.Directions>(StringComparer.OrdinalIgnoreCase);
            }

            private static string SafePinName(Function function, int index)
            {
                if (function == null || function.Pins == null || index < 0 || index >= function.Pins.Length)
                    return "";
                try
                {
                    var pin = function.Pins[index];
                    var nameProp = FindScalarPropertySafe(pin.GetType(), "Name");
                    if (nameProp != null && nameProp.CanRead)
                    {
                        var val = nameProp.GetValue(pin, null) as string;
                        if (!String.IsNullOrWhiteSpace(val)) return val.Trim();
                    }
                }
                catch (BaseException) { }
                catch (NullReferenceException) { }
                catch (System.Reflection.AmbiguousMatchException) { }
                catch (System.Reflection.TargetInvocationException) { }
                try
                {
                    string des = function.Properties.FUNC_CONNECTIONDESIGNATION[index + 1];
                    if (!String.IsNullOrWhiteSpace(des)) return des.Trim();
                }
                catch (BaseException) { }
                catch (NullReferenceException) { }
                return "";
            }

            private static bool IsMacroMetadataPlacement(object item)
            {
                if (item == null) return true;
                string typeName = item.GetType().Name;
                return String.Equals(typeName, "MacroBox", StringComparison.Ordinal) ||
                    String.Equals(typeName, "PlaceHolder", StringComparison.Ordinal);
            }

            private static bool IsOriginSentinelBox(PointD[] pts)
            {
                if (pts == null || pts.Length < 2) return true;
                double minX = Double.PositiveInfinity, minY = Double.PositiveInfinity;
                double maxX = Double.NegativeInfinity, maxY = Double.NegativeInfinity;
                for (int i = 0; i < pts.Length; i++)
                {
                    if (Double.IsNaN(pts[i].X) || Double.IsInfinity(pts[i].X) ||
                        Double.IsNaN(pts[i].Y) || Double.IsInfinity(pts[i].Y))
                        return true;
                    if (pts[i].X < minX) minX = pts[i].X;
                    if (pts[i].X > maxX) maxX = pts[i].X;
                    if (pts[i].Y < minY) minY = pts[i].Y;
                    if (pts[i].Y > maxY) maxY = pts[i].Y;
                }
                return Math.Abs(minX) < 1e-6 && Math.Abs(maxX) < 1e-6 &&
                    Math.Abs(minY) < 1e-6 && Math.Abs(maxY) < 1e-6;
            }

            private static string SafeSymbolName(Function function)
            {
                if (function == null) return "";
                try
                {
                    if (function.SymbolVariant != null && !String.IsNullOrWhiteSpace(function.SymbolVariant.SymbolName))
                        return function.SymbolVariant.SymbolName.Trim();
                }
                catch (BaseException) { }
                catch (NullReferenceException) { }
                return "";
            }

            private static void ScanAddedMacroPinsAndBounds(Page page, HashSet<string> priorIds,
                HashSet<string> priorFuncIds, out Function host, out Function[] addedFuncs,
                out InsertedSafetyMacroInfo info)
            {
                info = new InsertedSafetyMacroInfo();
                addedFuncs = page.Functions
                    .Where(f => f != null && f.IsValid && !priorFuncIds.Contains(f.ObjectIdentifier.ToString()) &&
                        !(f is ConnectionDefinitionPoint))
                    .ToArray();
                host = addedFuncs.FirstOrDefault(f => f is BoxedDevice || f is PLC)
                    ?? addedFuncs.FirstOrDefault(f => f.IsMainFunction && (f.Pins == null || f.Pins.Length != 1))
                    ?? addedFuncs.FirstOrDefault(f => f.IsMainFunction)
                    ?? (addedFuncs.Length > 0 ? addedFuncs[0] : null);
                info.Host = host;

                double minX = Double.PositiveInfinity, minY = Double.PositiveInfinity;
                double maxX = Double.NegativeInfinity, maxY = Double.NegativeInfinity;

                foreach (var func in addedFuncs)
                {
                    if (func.Pins == null) continue;
                    for (int i = 0; i < func.Pins.Length; i++)
                    {
                        PointD world = new PointD(func.Location.X + func.Pins[i].Location.X,
                            func.Location.Y + func.Pins[i].Location.Y);
                        if (world.X < minX) minX = world.X;
                        if (world.X > maxX) maxX = world.X;
                        if (world.Y < minY) minY = world.Y;
                        if (world.Y > maxY) maxY = world.Y;
                    }
                }

                var addedPlacements = page.AllFirstLevelPlacements
                    .Where(p => p != null && p.IsValid && !priorIds.Contains(p.ObjectIdentifier.ToString()))
                    .ToArray();
                foreach (var p in addedPlacements)
                {
                    if (p is G.TextBase) continue;
                    if (IsMacroMetadataPlacement(p)) continue;
                    var bboxMethod = FindParameterlessMethodSafe(p.GetType(), "GetBoundingBox");
                    if (bboxMethod != null)
                    {
                        try
                        {
                            var pts = bboxMethod.Invoke(p, null) as PointD[];
                            if (!IsOriginSentinelBox(pts))
                            {
                                foreach (var pt in pts)
                                {
                                    if (pt.X < minX) minX = pt.X;
                                    if (pt.X > maxX) maxX = pt.X;
                                    if (pt.Y < minY) minY = pt.Y;
                                    if (pt.Y > maxY) maxY = pt.Y;
                                }
                            }
                        }
                        catch (BaseException) { }
                        catch (System.Reflection.AmbiguousMatchException) { }
                        catch (System.Reflection.TargetInvocationException) { }
                    }
                }

                if (host is BoxedDevice && Double.IsInfinity(minX))
                {
                    minX = host.Location.X;
                    maxX = host.Location.X + 80.0;
                    minY = host.Location.Y;
                    maxY = host.Location.Y + 40.0;
                }
                if (Double.IsInfinity(minX))
                {
                    minX = 0.0; maxX = 0.0; minY = 0.0; maxY = 0.0;
                }

                info.BodyLeft = minX;
                info.BodyBottom = minY;
                info.BodyRight = maxX;
                info.BodyTop = maxY;

                // Score every candidate pin so external single-pin perimeter terminals (DCP / PLCCP)
                // strictly beat decorative internal multi-pin coils (e.g. K) sharing the same pin name.
                bool hasBody = info.BodyRight > info.BodyLeft && info.BodyTop > info.BodyBottom;
                var pinScores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var func in addedFuncs)
                {
                    if (func.Pins == null || func.Pins.Length == 0) continue;
                    int pinCount = func.Pins.Length;
                    string symName = SafeSymbolName(func);
                    bool isSinglePin = pinCount == 1;
                    bool isTerminalSymbol = symName.StartsWith("DCP", StringComparison.OrdinalIgnoreCase) ||
                        symName.StartsWith("PLCCP", StringComparison.OrdinalIgnoreCase);
                    for (int i = 0; i < pinCount; i++)
                    {
                        string pinName = SafePinName(func, i);
                        if (pinName.Length == 0) continue;
                        PointD world = new PointD(func.Location.X + func.Pins[i].Location.X,
                            func.Location.Y + func.Pins[i].Location.Y);
                        PinBase.Directions dir = func.Pins[i].Direction;

                        int score = 0;
                        if (isSinglePin) score += 1000;
                        if (isTerminalSymbol) score += 500;
                        if (hasBody)
                        {
                            double distTop = Math.Abs(info.BodyTop - world.Y);
                            double distBottom = Math.Abs(world.Y - info.BodyBottom);
                            double distLeft = Math.Abs(world.X - info.BodyLeft);
                            double distRight = Math.Abs(info.BodyRight - world.X);
                            double distVertEdge = Math.Min(distTop, distBottom);
                            double distAnyEdge = Math.Min(distVertEdge, Math.Min(distLeft, distRight));

                            if (distVertEdge <= 4.5) score += 200;
                            else if (distAnyEdge <= 4.5) score += 150;
                            else if (distAnyEdge <= 8.5) score += 50;

                            if ((dir == PinBase.Directions.Up && distTop <= 6.0) ||
                                (dir == PinBase.Directions.Down && distBottom <= 6.0))
                                score += 100;
                        }

                        int prevScore;
                        if (!pinScores.TryGetValue(pinName, out prevScore) || score > prevScore)
                        {
                            pinScores[pinName] = score;
                            info.PinCoords[pinName] = world;
                            info.PinDirs[pinName] = dir;
                        }
                    }
                }
            }

            private static void RemoveAddedPlacements(Page page, HashSet<string> priorIds)
            {
                foreach (var added in page.AllFirstLevelPlacements
                    .Where(p => p != null && p.IsValid && !priorIds.Contains(p.ObjectIdentifier.ToString())).ToArray())
                {
                    try { added.Remove(); }
                    catch (BaseException) { }
                }
            }

            private static void RollbackSafetyMacro(Page page, CircuitBlockResult result, InsertedSafetyMacroInfo info)
            {
                if (info == null) return;
                if (page != null && info.PriorIds != null)
                    RemoveAddedPlacements(page, info.PriorIds);
                if (result != null && info.AddedFuncs != null)
                {
                    for (int i = 0; i < info.AddedFuncs.Length; i++)
                        result.Functions.Remove(info.AddedFuncs[i]);
                }
            }

            private static InsertedSafetyMacroInfo TryInsertSafetyRelayMacro(Page page, CircuitBlockResult result,
                SafetySystemConfig config, string ctrlTag, string ctrlDesc, PointD origin,
                double targetTopY, double minPinX, double grid, double minFrameLeft,
                Func<InsertedSafetyMacroInfo, bool> validator = null)
            {
                string[] macroPaths = ResolveSafetyMacroCandidates(page.Project, config);
                if (macroPaths.Length == 0) return null;

                var variants = new List<int>();
                if (config.ControllerMacroVariant >= 0)
                    variants.Add(config.ControllerMacroVariant);
                for (int v = 0; v < 16; v++)
                    if (!variants.Contains(v)) variants.Add(v);

                InsertedSafetyMacroInfo firstUnvalidated = null;
                string firstUnvalidatedPath = null;
                int firstUnvalidatedVariant = -1;

                for (int mp = 0; mp < macroPaths.Length; mp++)
                {
                    string macroPath = macroPaths[mp];
                    for (int vi = 0; vi < variants.Count; vi++)
                    {
                        int variant = variants[vi];
                        try
                        {
                            using (var probe = new WindowMacro())
                            {
                                probe.Open(macroPath, page.Project, WindowMacro.Enums.RepresentationType.MultiLine, variant, false);
                                if (probe.RepresentationType != WindowMacro.Enums.RepresentationType.MultiLine)
                                    continue;
                            }
                        }
                        catch (BaseException) { continue; }
                        catch (ApplicationException) { continue; }
                        catch (IOException) { continue; }

                        var priorIds = new HashSet<string>(
                            page.AllFirstLevelPlacements
                                .Where(p => p != null && p.IsValid)
                                .Select(p => p.ObjectIdentifier.ToString()),
                            StringComparer.Ordinal);
                        var priorFuncIds = new HashSet<string>(
                            page.Functions
                                .Where(f => f != null && f.IsValid)
                                .Select(f => f.ObjectIdentifier.ToString()),
                            StringComparer.Ordinal);

                        PointD currentOrigin = origin;
                        Function host = null;
                        Function[] addedFuncs = null;
                        InsertedSafetyMacroInfo info = null;
                        bool insertOk = true;

                        for (int pass = 0; pass < 2; pass++)
                        {
                            try
                            {
                                new Insert().WindowMacro(macroPath, WindowMacro.Enums.RepresentationType.MultiLine, variant,
                                    page, currentOrigin, Insert.MoveKind.Absolute, WindowMacro.Enums.NumerationMode.None);
                                foreach (var grp in page.AllFirstLevelPlacements.OfType<Eplan.EplApi.DataModel.Group>()
                                    .Where(g => g != null && g.IsValid && !priorIds.Contains(g.ObjectIdentifier.ToString())).ToArray())
                                {
                                    grp.DeepUnGroup();
                                }
                            }
                            catch (BaseException)
                            {
                                RemoveAddedPlacements(page, priorIds);
                                insertOk = false;
                                break;
                            }

                            ScanAddedMacroPinsAndBounds(page, priorIds, priorFuncIds, out host, out addedFuncs, out info);
                            if (addedFuncs.Length == 0 || host == null)
                            {
                                RemoveAddedPlacements(page, priorIds);
                                insertOk = false;
                                break;
                            }

                            if (pass == 0 && info.PinCoords.Count > 0)
                            {
                                PointD anchorPin;
                                if (!TryGetMacroPin(info, config.SupplyPins[0], out anchorPin))
                                    anchorPin = info.PinCoords.Values.OrderBy(pt => pt.X).ThenByDescending(pt => pt.Y).First();

                                double maxUpY = info.PinCoords.Values.Max(pt => pt.Y);
                                double desiredAnchorX = Snap(Math.Max(minPinX, anchorPin.X), grid);
                                double desiredTopY = Snap(targetTopY, grid);
                                double dx = desiredAnchorX - anchorPin.X;
                                double dy = desiredTopY - maxUpY;

                                if (Math.Abs(dx) > Tolerance || Math.Abs(dy) > Tolerance)
                                {
                                    RemoveAddedPlacements(page, priorIds);
                                    currentOrigin = new PointD(currentOrigin.X + dx, currentOrigin.Y + dy);
                                    continue;
                                }
                            }
                            break;
                        }

                        if (!insertOk || info == null || host == null) continue;
                        info.PriorIds = priorIds;
                        info.AddedFuncs = addedFuncs;

                        if (validator != null && !validator(info))
                        {
                            if (firstUnvalidated == null)
                            {
                                firstUnvalidated = info;
                                firstUnvalidatedPath = macroPath;
                                firstUnvalidatedVariant = variant;
                            }
                            RemoveAddedPlacements(page, priorIds);
                            continue;
                        }

                        FinalizeInsertedSafetyMacro(page, result, config, host, addedFuncs, info, ctrlTag, ctrlDesc, minFrameLeft);
                        return info;
                    }
                }

                if (firstUnvalidated != null && !config.AllowMacroFallback)
                {
                    string foundPins = String.Join(", ", firstUnvalidated.PinCoords.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray());
                    throw new InvalidOperationException(
                        "Safety controller macro '" + Path.GetFileName(firstUnvalidatedPath) + "' (variant " +
                        firstUnvalidatedVariant.ToString(CultureInfo.InvariantCulture) +
                        ") could not map required safety pins. Discovered macro pins: [" + foundPins + "].");
                }
                return null;
            }

            private static void FinalizeInsertedSafetyMacro(Page page, CircuitBlockResult result,
                SafetySystemConfig config, Function host, Function[] addedFuncs, InsertedSafetyMacroInfo info,
                string ctrlTag, string ctrlDesc, double minFrameLeft)
            {
                host.Name = ctrlTag;
                string desiredHostVis = VisibleTag(ctrlTag);
                if (!String.IsNullOrWhiteSpace(desiredHostVis))
                {
                    host.VisibleName = desiredHostVis;
                    if (host.Name != ctrlTag) host.Name = ctrlTag;
                }
                host.IsMainFunction = true;
                double bodyLeft = info.BodyRight > info.BodyLeft ? info.BodyLeft : host.Location.X;
                double bodyTop = info.BodyTop > info.BodyBottom ? info.BodyTop : host.Location.Y;
                double availLeftW = Math.Max(12.0, (bodyLeft - 6.0) - (minFrameLeft + 4.0));
                string safeDesc = String.IsNullOrWhiteSpace(ctrlDesc)
                    ? ""
                    : SafetyWrapTextToWidth(ctrlDesc, availLeftW, 1.8, 3, "");
                if (!String.IsNullOrWhiteSpace(safeDesc))
                    host.Properties.FUNC_TEXT = Localized(safeDesc);
                if (!String.IsNullOrWhiteSpace(config.ControllerPartNumber))
                    AttachOptionalArticle(host, config.ControllerPartNumber, "1");

                int hostDtPropId = (!String.IsNullOrWhiteSpace(host.VisibleName) && host.VisibleName != "=") ? 20010 : 20006;
                double labelRelX = bodyLeft - host.Location.X - 6.0;
                double labelRelTopY = bodyTop - host.Location.Y;
                host.SwitchLocalPropertyPlacements(true);
                foreach (var old in host.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                EplanApiToolkit.AppendProperty(host, MakeProperty(hostDtPropId, 0),
                    new PointD(labelRelX, labelRelTopY - 6.0), 2.2, G.TextBase.JustificationType.TopRight);
                if (!String.IsNullOrWhiteSpace(config.ControllerPartNumber))
                {
                    AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                    partProp.Index = 1;
                    EplanApiToolkit.AppendProperty(host, partProp,
                        new PointD(labelRelX, labelRelTopY - 12.0), 1.7, G.TextBase.JustificationType.TopRight);
                }
                EplanApiToolkit.AppendProperty(host, Properties.Function.FUNC_TEXT,
                    new PointD(labelRelX, labelRelTopY - 17.5), 1.8, G.TextBase.JustificationType.TopRight);

                foreach (var child in addedFuncs)
                {
                    if (!child.Equals(host))
                    {
                        var savedPins = new string[child.Pins != null ? child.Pins.Length : 0];
                        for (int i = 0; i < savedPins.Length; i++)
                            savedPins[i] = SafePinName(child, i);
                        child.IsMainFunction = false;
                        child.VisibleName = "";
                        child.Name = ctrlTag;
                        for (int i = 0; i < savedPins.Length; i++)
                        {
                            if (!String.IsNullOrWhiteSpace(savedPins[i]))
                            {
                                try { child.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = savedPins[i]; }
                                catch (BaseException) { }
                            }
                        }
                    }
                    result.Functions.Add(child);
                }
            }

            private static void ArrangeRightLabels(Function function, double rightOffset, double topOffset,
                double spacing, double height, bool showPart)
            {
                string full = function.Name ?? "";
                int location = full.IndexOf('+');
                string desired = location >= 0 ? full.Substring(location) : full;
                if (!String.IsNullOrWhiteSpace(desired) && function.VisibleName != desired)
                {
                    function.VisibleName = desired;
                    if (function.Name != full) function.Name = full;
                }
                bool hasVisibleTag = !String.IsNullOrWhiteSpace(function.VisibleName) && function.VisibleName != "=" &&
                    (location < 0 || function.VisibleName == desired);

                if (!function.UseLocalPropertyPlacements) function.SwitchLocalPropertyPlacements(true);
                foreach (var old in function.PropertyPlacements.ToArray())
                {
                    if (old.DisplayedProperty.AsInt == 20022) continue;
                    if (old.IsValid) old.Remove();
                }
                double y = topOffset;
                EplanApiToolkit.AppendProperty(function, MakeProperty(hasVisibleTag ? 20010 : 20006, 0),
                    new PointD(rightOffset, y), height + 0.3, G.TextBase.JustificationType.TopLeft);
                y -= spacing;
                if (showPart)
                {
                    AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                    partProp.Index = 1;
                    EplanApiToolkit.AppendProperty(function, partProp,
                        new PointD(rightOffset, y), height - 0.1, G.TextBase.JustificationType.TopLeft);
                    y -= spacing;
                }
                EplanApiToolkit.AppendProperty(function, Properties.Function.FUNC_TEXT,
                    new PointD(rightOffset, y), height, G.TextBase.JustificationType.TopLeft);
            }

            private static void ConnectPinToLane(Page page, double pinX, double laneX, double trackY)
            {
                if (Math.Abs(pinX - laneX) <= Tolerance) return;
                bool goingRight = laneX > pinX;
                AddCorner(page, new PointD(pinX, trackY), goingRight, false);
                AddCorner(page, new PointD(laneX, trackY), !goingRight, true);
            }

            private static bool TryGetMacroPin(InsertedSafetyMacroInfo info, string pinName, out PointD coord)
            {
                coord = new PointD(0, 0);
                if (info == null || String.IsNullOrWhiteSpace(pinName)) return false;
                string req = pinName.Trim();
                if (info.PinCoords.TryGetValue(req, out coord)) return true;
                foreach (var kv in info.PinCoords)
                {
                    int colon = kv.Key.LastIndexOf(':');
                    if (colon >= 0 && colon + 1 < kv.Key.Length &&
                        String.Equals(kv.Key.Substring(colon + 1).Trim(), req, StringComparison.OrdinalIgnoreCase))
                    {
                        coord = kv.Value;
                        return true;
                    }
                }
                return false;
            }

            private static bool TryResolveMacroInputPins(InsertedSafetyMacroInfo info, string[] configuredPins,
                out PointD pCh1Send, out PointD pCh1Recv, out PointD pCh2Send, out PointD pCh2Recv)
            {
                pCh1Send = new PointD(0, 0);
                pCh1Recv = new PointD(0, 0);
                pCh2Send = new PointD(0, 0);
                pCh2Recv = new PointD(0, 0);
                if (info == null || info.PinCoords.Count == 0) return false;

                var candidateSets = new List<string[]>();
                if (configuredPins != null && configuredPins.Length == 4)
                    candidateSets.Add(configuredPins);
                // Multi-vendor dual-channel safety relay input pin conventions:
                candidateSets.Add(new[] { "S11", "S12", "S21", "S22" });
                candidateSets.Add(new[] { "T11", "T12", "T21", "T22" });
                candidateSets.Add(new[] { "T1", "IN1", "T2", "IN2" });
                candidateSets.Add(new[] { "IN1", "T1", "IN2", "T2" });
                candidateSets.Add(new[] { "T11", "IN1", "T21", "IN2" });
                candidateSets.Add(new[] { "S11", "IN1", "S21", "IN2" });
                candidateSets.Add(new[] { "S11", "Y1", "S21", "Y2" });
                candidateSets.Add(new[] { "T1", "Y1", "T2", "Y2" });
                candidateSets.Add(new[] { "S11", "S12", "Y1", "Y2" });
                candidateSets.Add(new[] { "Y1", "Y2", "S21", "S22" });

                for (int i = 0; i < candidateSets.Count; i++)
                {
                    var s = candidateSets[i];
                    if (TryGetMacroPin(info, s[0], out pCh1Send) &&
                        TryGetMacroPin(info, s[1], out pCh1Recv) &&
                        TryGetMacroPin(info, s[2], out pCh2Send) &&
                        TryGetMacroPin(info, s[3], out pCh2Recv))
                        return true;
                }
                return false;
            }

            private static void ResolveMacroResetPins(InsertedSafetyMacroInfo info, SafetySystemConfig config,
                double defaultFeedX, double defaultRetX, double defaultBottomY,
                out double feedX, out double retX, out double bottomPinY)
            {
                feedX = defaultFeedX;
                retX = defaultRetX;
                bottomPinY = defaultBottomY;
                if (info == null || info.PinCoords.Count == 0) return;

                PointD p1, p2;
                if (config.ResetLoopPins != null && config.ResetLoopPins.Length == 2 &&
                    TryGetMacroPin(info, config.ResetLoopPins[0], out p1) &&
                    TryGetMacroPin(info, config.ResetLoopPins[1], out p2))
                {
                    feedX = Math.Min(p1.X, p2.X);
                    retX = Math.Max(p1.X, p2.X);
                    bottomPinY = Math.Min(p1.Y, p2.Y);
                    return;
                }

                string[][] resetAliases = new[]
                {
                    new[] { "S34", "S52" },
                    new[] { "S33", "S34" },
                    new[] { "Y1", "Y2" },
                    new[] { "S33", "Y2" },
                    new[] { "S11", "S34" },
                    new[] { "R1", "R2" }
                };
                for (int i = 0; i < resetAliases.Length; i++)
                {
                    if (TryGetMacroPin(info, resetAliases[i][0], out p1) &&
                        TryGetMacroPin(info, resetAliases[i][1], out p2))
                    {
                        feedX = Math.Min(p1.X, p2.X);
                        retX = Math.Max(p1.X, p2.X);
                        bottomPinY = Math.Min(p1.Y, p2.Y);
                        return;
                    }
                }

                string zeroPin = config.SupplyPins != null && config.SupplyPins.Length > 1 ? config.SupplyPins[1].Trim() : "A2";
                double minPinY = info.PinCoords.Values.Min(pt => pt.Y);
                var bottomCandidates = info.PinCoords
                    .Where(kv => !String.Equals(kv.Key, zeroPin, StringComparison.OrdinalIgnoreCase) &&
                        ((info.PinDirs.ContainsKey(kv.Key) && info.PinDirs[kv.Key] == PinBase.Directions.Down) ||
                         Math.Abs(kv.Value.Y - minPinY) <= 4.0))
                    .OrderBy(kv => kv.Value.X)
                    .ToArray();
                if (bottomCandidates.Length >= 2)
                {
                    feedX = bottomCandidates[0].Value.X;
                    retX = bottomCandidates[bottomCandidates.Length - 1].Value.X;
                    bottomPinY = Math.Min(bottomCandidates[0].Value.Y, bottomCandidates[bottomCandidates.Length - 1].Value.Y);
                }
            }

            private static void PlaceCompactIndustrialSafetyRelay(Page page, CircuitBlockResult result,
                SafetySystemConfig config, string ctrlTag, string ctrlDesc,
                double boxLeft, double boxBottom, double boxRight, double boxTop, double coilX, double minFrameLeft)
            {
                double availLeftW = (boxLeft - 4.0) - (minFrameLeft + 4.0);
                double tagEstW = SafetyEstimateTextWidthMm(VisibleTag(ctrlTag), 2.1);
                bool placeLabelsInsideLeft = availLeftW < Math.Max(12.0, tagEstW);
                double descBudget = placeLabelsInsideLeft
                    ? Math.Max(16.0, Math.Min(36.0, (boxRight - boxLeft) * 0.45))
                    : Math.Max(12.0, availLeftW);
                string wrappedCtrlDesc = String.IsNullOrWhiteSpace(ctrlDesc)
                    ? "" : SafetyWrapTextToWidth(ctrlDesc, descBudget, 1.7, 3, "");

                var box = AddDeviceBox(page, ctrlTag, new PointD(boxLeft, boxBottom), new PointD(boxRight, boxTop),
                    wrappedCtrlDesc, null);
                box.IsMainFunction = true;
                if (!String.IsNullOrWhiteSpace(config.ControllerPartNumber))
                    AttachOptionalArticle(box, config.ControllerPartNumber, "1");
                else
                    MarkPending(box, ctrlDesc, new PointD(3, -6));
                box.VisibleName = VisibleTag(ctrlTag);
                if (box.Name != ctrlTag) box.Name = ctrlTag;

                // Clean left-outside labels matching R05 compact safety relay style, clamped inside minFrameLeft + 4 mm.
                int boxDtPropId = (!String.IsNullOrWhiteSpace(box.VisibleName) && box.VisibleName != "=") ? 20010 : 20006;
                box.SwitchLocalPropertyPlacements(true);
                foreach (var old in box.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();

                double topRelY = boxTop - box.Location.Y;
                double botRelY = boxBottom - box.Location.Y;
                if (!placeLabelsInsideLeft)
                {
                    double leftRelX = boxLeft - box.Location.X - 4.0;
                    double partH = 1.65;
                    if (!String.IsNullOrWhiteSpace(config.ControllerPartNumber))
                    {
                        double pw = SafetyEstimateTextWidthMm(config.ControllerPartNumber.Trim(), partH);
                        if (pw > availLeftW && pw > Tolerance)
                            partH = Math.Max(1.15, partH * (availLeftW / pw));
                    }
                    EplanApiToolkit.AppendProperty(box, MakeProperty(boxDtPropId, 0),
                        new PointD(leftRelX, topRelY - 6.0), 2.1, G.TextBase.JustificationType.TopRight);
                    if (!String.IsNullOrWhiteSpace(config.ControllerPartNumber))
                    {
                        AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                        partProp.Index = 1;
                        EplanApiToolkit.AppendProperty(box, partProp,
                            new PointD(leftRelX, topRelY - 12.0), partH, G.TextBase.JustificationType.TopRight);
                    }
                    EplanApiToolkit.AppendProperty(box, Properties.Function.FUNC_TEXT,
                        new PointD(leftRelX, topRelY - 18.0), 1.7, G.TextBase.JustificationType.TopRight);
                }
                else
                {
                    // Narrow left margin (e.g. 3 E-stops): anchor cleanly at minFrameLeft + 4 mm with TopLeft so zero clipping occurs.
                    double safeLeftRelX = (minFrameLeft + 4.0) - box.Location.X;
                    double belowRelY = botRelY - 3.0;
                    EplanApiToolkit.AppendProperty(box, MakeProperty(boxDtPropId, 0),
                        new PointD(safeLeftRelX, belowRelY), 1.9, G.TextBase.JustificationType.TopLeft);
                    if (!String.IsNullOrWhiteSpace(config.ControllerPartNumber))
                    {
                        AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                        partProp.Index = 1;
                        EplanApiToolkit.AppendProperty(box, partProp,
                            new PointD(safeLeftRelX, belowRelY - 4.0), 1.45, G.TextBase.JustificationType.TopLeft);
                    }
                    EplanApiToolkit.AppendProperty(box, Properties.Function.FUNC_TEXT,
                        new PointD(safeLeftRelX, belowRelY - 8.0), 1.5, G.TextBase.JustificationType.TopLeft);
                }
                result.Functions.Add(box);

                // Heavy industrial relay outer frame (0.25 mm black).
                var outer = new G.Rectangle();
                outer.Create(page);
                outer.SetArea(new PointD(boxLeft, boxBottom), new PointD(boxRight, boxTop));
                outer.Pen = new G.Pen(0, 0, 1.0, 0.25, outer.Pen.LineEndType);

                // Internal 24V DC coil diagram aligned between A1 (top) and A2 (bottom) at coilX.
                double midY = (boxBottom + boxTop) / 2.0;
                double coilHalfW = 4.0;
                double coilHalfH = 3.5;
                var coilRect = new G.Rectangle();
                coilRect.Create(page);
                coilRect.SetArea(new PointD(coilX - coilHalfW, midY - coilHalfH), new PointD(coilX + coilHalfW, midY + coilHalfH));
                coilRect.Pen = new G.Pen(0, 0, 1.0, 0.20, coilRect.Pen.LineEndType);

                var topLead = new G.Line();
                topLead.Create(page, new PointD(coilX, boxTop - 6.5), new PointD(coilX, midY + coilHalfH));
                topLead.Pen = new G.Pen(0, 0, 1.0, 0.16, topLead.Pen.LineEndType);

                var botLead = new G.Line();
                botLead.Create(page, new PointD(coilX, midY - coilHalfH), new PointD(coilX, boxBottom + 6.5));
                botLead.Pen = new G.Pen(0, 0, 1.0, 0.16, botLead.Pen.LineEndType);

                var coilCaption = AddZoneLabel(page, "24V DC", new PointD(coilX + coilHalfW + 2.0, midY + 1.2), 1.35);
                coilCaption.Justification = G.TextBase.JustificationType.TopLeft;
                SetTextColor(coilCaption, 5);

                // Model / category caption inside the right interior of the compact safety relay.
                double infoCenterX = (coilX + coilHalfW + 14.0 + boxRight) / 2.0;
                if (boxRight - (coilX + coilHalfW + 14.0) >= 24.0)
                {
                    string modelLine = !String.IsNullOrWhiteSpace(config.ControllerPartNumber)
                        ? config.ControllerPartNumber.Trim()
                        : ctrlDesc;
                    var modelLbl = AddZoneLabel(page, modelLine, new PointD(infoCenterX, midY + 3.0), 1.45);
                    modelLbl.Justification = G.TextBase.JustificationType.TopCenter;
                    SetTextColor(modelLbl, 5);

                    string catLine = String.IsNullOrWhiteSpace(config.SafetyCategoryNote)
                        ? "PL d / Cat. 3"
                        : config.SafetyCategoryNote.Trim();
                    var catLbl = AddZoneLabel(page, catLine, new PointD(infoCenterX, midY - 1.5), 1.3);
                    catLbl.Justification = G.TextBase.JustificationType.TopCenter;
                    SetTextColor(catLbl, 5);
                }
            }

            private static void PlaceR05SafetyNoteBox(Page page, SafetySystemConfig config,
                ResolvedPlan plan, List<SafetyOutputZoneSpec> zones,
                double left, double bottom, double right, double top)
            {
                string title = String.IsNullOrWhiteSpace(config.NoteTitle)
                    ? "安全急停与双路 STO 回路说明"
                    : config.NoteTitle.Trim();
                var bullets = new List<string>();

                if (config.NoteLines != null)
                {
                    var cleaned = config.NoteLines
                        .Where(l => !String.IsNullOrWhiteSpace(l))
                        .Select(l => l.Trim())
                        .ToArray();
                    if (cleaned.Length == 0) return;
                    bullets.AddRange(cleaned);
                }
                else
                {
                    string cat = String.IsNullOrWhiteSpace(config.SafetyCategoryNote)
                        ? "PL d / Cat. 3"
                        : config.SafetyCategoryNote.Trim();
                    bullets.Add("安全等级: " + cat + "；双通道独立核对，严禁短接 CH1/CH2；");
                    if (zones != null && zones.Count > 0)
                    {
                        foreach (var z in zones)
                        {
                            string p1 = z.Channel1OutputPins[0].Trim() + "-" + z.Channel1OutputPins[1].Trim();
                            string p2 = z.Channel2OutputPins[0].Trim() + "-" + z.Channel2OutputPins[1].Trim();
                            string targets = (z.TargetDescriptions != null && z.TargetDescriptions.Length > 0)
                                ? " -> " + String.Join("/", z.TargetDescriptions.Where(t => !String.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToArray())
                                : "";
                            bullets.Add(z.ZoneName.Trim() + ": 触点 " + p1 + " (" + z.Sto1Net.Trim() +
                                ") 与 " + p2 + " (" + z.Sto2Net.Trim() + ") 同步断开" + targets + "；");
                        }
                    }
                    if (!String.IsNullOrWhiteSpace(config.AuxMonitorNet) &&
                        config.AuxMonitorPins != null && config.AuxMonitorPins.Length == 2)
                    {
                        bullets.Add("辅助触点 " + config.AuxMonitorPins[0].Trim() + "-" + config.AuxMonitorPins[1].Trim() +
                            " (" + config.AuxMonitorNet.Trim() + ") 送入 PLC DI 报急停状态并参与联锁。");
                    }
                    if (!String.IsNullOrWhiteSpace(config.ResetButtonTag) || plan.EdmContacts.Length > 0)
                    {
                        bullets.Add("EDM 强制导向反馈与复位回路经 " + config.ResetLoopPins[0].Trim() + "-" +
                            config.ResetLoopPins[1].Trim() + " 闭环监测。");
                    }
                }

                if (bullets.Count == 0 || !(right - left >= 60.0) || !(top - bottom >= 28.0))
                    return;

                var border = new G.Rectangle();
                border.Create(page);
                border.SetArea(new PointD(left, bottom), new PointD(right, top));
                border.Pen = new G.Pen(0, 0, 1.0, 0.25, border.Pen.LineEndType);

                double usableTextW = Math.Max(40.0, (right - left) - 10.0);
                double titleH = 1.85;
                double titleEstW = SafetyEstimateTextWidthMm(title, titleH);
                if (titleEstW > usableTextW && titleEstW > Tolerance)
                    titleH = Math.Max(1.35, titleH * (usableTextW / titleEstW));
                var titleLabel = AddZoneLabel(page, title, new PointD(left + 5.0, top - 4.0), titleH);
                titleLabel.Justification = G.TextBase.JustificationType.TopLeft;
                SetTextColor(titleLabel, 5);

                double availableH = Math.Max(16.0, (top - bottom) - 16.0);
                double rowH = 1.5;
                var wrappedBullets = new List<Tuple<string, int>>();
                int totalLines = 0;
                for (int i = 0; i < bullets.Count; i++)
                {
                    string raw = bullets[i];
                    if (!raw.StartsWith("·", StringComparison.Ordinal) && !raw.StartsWith("-", StringComparison.Ordinal))
                        raw = "· " + raw;
                    string wrapped = SafetyWrapTextToWidth(raw, usableTextW, rowH, 3, "  ");
                    int lc = wrapped.Split(new[] { '\n' }).Length;
                    wrappedBullets.Add(Tuple.Create(wrapped, lc));
                    totalLines += lc;
                }
                if (totalLines > bullets.Count && totalLines * 3.6 + Math.Max(0, bullets.Count - 1) * 1.5 > availableH)
                {
                    rowH = 1.25;
                    wrappedBullets.Clear();
                    totalLines = 0;
                    for (int i = 0; i < bullets.Count; i++)
                    {
                        string raw = bullets[i];
                        if (!raw.StartsWith("·", StringComparison.Ordinal) && !raw.StartsWith("-", StringComparison.Ordinal))
                            raw = "· " + raw;
                        string wrapped = SafetyWrapTextToWidth(raw, usableTextW, rowH, 3, "  ");
                        int lc = wrapped.Split(new[] { '\n' }).Length;
                        wrappedBullets.Add(Tuple.Create(wrapped, lc));
                        totalLines += lc;
                    }
                }

                double singleLineStep = totalLines == bullets.Count
                    ? Math.Min(8.5, Math.Max(6.5, availableH / Math.Max(1, bullets.Count)))
                    : Math.Min(4.8, Math.Max(2.8, (availableH - Math.Max(0, bullets.Count - 1) * 1.4) / Math.Max(1, totalLines)));
                double bulletGap = totalLines == bullets.Count ? 0.0 : 1.4;
                double cursorY = top - 12.5;
                for (int i = 0; i < wrappedBullets.Count; i++)
                {
                    if (cursorY < bottom + 3.0) break;
                    var rowLabel = AddZoneLabel(page, wrappedBullets[i].Item1, new PointD(left + 5.0, cursorY), rowH);
                    rowLabel.Justification = G.TextBase.JustificationType.TopLeft;
                    SetTextColor(rowLabel, 5);
                    cursorY -= wrappedBullets[i].Item2 * singleLineStep + bulletGap;
                }
            }

            private static CircuitBlockResult DrawR05CompactCombinedPage(Page page, SafetySystemConfig config,
                ResolvedPlan plan, PlannedPageDetail detail, HashSet<string> placedCableTags,
                List<TerminalStrip> strips, ref int stripIndex)
            {
                var result = new CircuitBlockResult();
                double grid = plan.Grid;
                int nE = plan.EStops.Length;
                bool hasAux = !String.IsNullOrWhiteSpace(config.AuxMonitorNet) &&
                              config.AuxMonitorPins != null && config.AuxMonitorPins.Length == 2;
                int nOut = detail.OutputZones.Count * 2 + (hasAux ? 1 : 0);

                // Left-middle compact safety relay dimensions scaled cleanly to area & E-stop count.
                double usableH = plan.Top - plan.Bottom;
                double boxBottom = Snap(plan.Bottom + (usableH >= 224.0 ? 72.0 : 64.0), grid);
                double boxHeight = usableH >= 224.0 ? 40.0 : 36.0;
                double boxTop = Snap(boxBottom + boxHeight, grid);
                double topRailY = SnapDown(plan.Top - 12.0, grid);
                if (boxTop > topRailY - 104.0)
                {
                    boxTop = SnapDown(topRailY - 104.0, grid);
                    boxBottom = SnapDown(boxTop - boxHeight, grid);
                }

                double laneGap = nE == 1 ? SnapUp(24.0, grid) : (nE == 2 ? SnapUp(20.0, grid) : SnapUp(16.0, grid));
                double ch2Offset = nE == 1 ? SnapUp(36.0, grid) : (nE == 2 ? SnapUp(32.0, grid) : SnapUp(24.0, grid));
                double stationWidth = ch2Offset + laneGap;
                double stationStep = SnapUp(stationWidth + 12.0, grid);

                string ctrlTag = config.ControllerTag.Trim();
                string ctrlDesc = String.IsNullOrWhiteSpace(config.ControllerDescription)
                    ? "安全继电器" : config.ControllerDescription.Trim();
                string[] relayInPins = plan.RelayInputPins ?? ResolveRelayInputPins(config);

                double railFeedX = SnapUp(plan.Left + 8.0, grid);
                double tagEstW = SafetyEstimateTextWidthMm(VisibleTag(ctrlTag), 2.1);
                double partEstW = String.IsNullOrWhiteSpace(config.ControllerPartNumber)
                    ? 0.0 : SafetyEstimateTextWidthMm(config.ControllerPartNumber.Trim(), 1.65);
                double desiredLeftOffset = Math.Min(32.0, Math.Max(16.0, 4.0 + Math.Max(tagEstW, Math.Min(partEstW, 20.0)) + 6.0));
                double boxLeft;
                if (nE == 1)
                    boxLeft = SnapUp(plan.Left + Math.Max(36.0, desiredLeftOffset), grid);
                else if (nE == 2)
                    boxLeft = SnapUp(plan.Left + Math.Min(24.0, Math.Max(16.0, desiredLeftOffset)), grid);
                else
                    boxLeft = SnapUp(plan.Left + 12.0, grid);
                double supX = Snap(boxLeft + 8.0, grid);
                double baseStationX = Snap(supX + 20.0, grid);
                double lastStationEndX = baseStationX + (nE - 1) * stationStep + stationWidth;
                double boxRight = SnapUp(Math.Max(boxLeft + 80.0, lastStationEndX + 8.0), grid);

                // Try vendor RT=1 macro first (probing variants 0..15 and multi-vendor input pin aliases).
                // Never commit a macro whose required E-stop input pins cannot be mapped!
                double macroMinPinX = Math.Max(railFeedX + 16.0, SnapUp(plan.Left + 4.0 + Math.Min(24.0, Math.Max(tagEstW, partEstW)) + 14.0, grid));
                double maxMacroPinX = SnapDown(plan.Right - Math.Max(120.0, nOut * 20.0 + 48.0), grid);
                if (macroMinPinX > maxMacroPinX) macroMinPinX = railFeedX + 16.0;
                var macroInfo = TryInsertSafetyRelayMacro(page, result, config, ctrlTag, ctrlDesc,
                    new PointD(boxLeft, boxTop), boxTop, macroMinPinX, grid, plan.Left,
                    info =>
                    {
                        PointD t1, t2, t3, t4;
                        return TryResolveMacroInputPins(info, relayInPins, out t1, out t2, out t3, out t4);
                    });
                bool placedMacro = macroInfo != null;

                double a1X = supX;
                double a2X = supX;
                double relayTopY = boxTop;
                double relayBottomY = boxBottom;
                bool hasMacroInputPins = false;
                double macroS11X = 0.0, macroS12X = 0.0, macroS21X = 0.0, macroS22X = 0.0;

                if (placedMacro)
                {
                    if (macroInfo.BodyRight > macroInfo.BodyLeft)
                    {
                        boxLeft = Math.Min(boxLeft, SnapDown(macroInfo.BodyLeft, grid));
                        boxRight = Math.Max(boxRight, SnapUp(macroInfo.BodyRight, grid));
                    }
                    if (macroInfo.BodyTop > macroInfo.BodyBottom)
                    {
                        relayTopY = Snap(macroInfo.BodyTop, grid);
                        relayBottomY = Snap(macroInfo.BodyBottom, grid);
                    }
                    PointD pA1, pA2;
                    if (TryGetMacroPin(macroInfo, config.SupplyPins[0], out pA1))
                    {
                        a1X = pA1.X;
                        relayTopY = pA1.Y;
                    }
                    if (TryGetMacroPin(macroInfo, config.SupplyPins[1], out pA2))
                    {
                        a2X = pA2.X;
                        relayBottomY = Math.Min(relayBottomY, pA2.Y);
                    }
                    else
                    {
                        a2X = a1X;
                    }

                    PointD pS11, pS12, pS21, pS22;
                    if (TryResolveMacroInputPins(macroInfo, relayInPins, out pS11, out pS12, out pS21, out pS22))
                    {
                        hasMacroInputPins = true;
                        macroS11X = pS11.X;
                        macroS12X = pS12.X;
                        macroS21X = pS21.X;
                        macroS22X = pS22.X;
                        relayTopY = Math.Max(relayTopY, Math.Max(Math.Max(pS11.Y, pS12.Y), Math.Max(pS21.Y, pS22.Y)));

                        // Choose baseStationX >= a1X + 20 so cyan field box clears A1 drop AND dogleg lanes never collide with other macro pin Xs.
                        double candidateBase = SnapUp(a1X + 20.0, grid);
                        double[] otherPinXs = macroInfo.PinCoords.Values.Select(pt => pt.X).Concat(new[] { a1X }).Distinct().ToArray();
                        for (int shift = 0; shift < 20; shift++)
                        {
                            double tryBase = candidateBase + shift * grid;
                            double tryFirstXA = tryBase;
                            double tryFirstXC = tryBase + ch2Offset;
                            double tryLastXB = tryBase + (nE - 1) * stationStep + laneGap;
                            double tryLastXD = tryBase + (nE - 1) * stationStep + ch2Offset + laneGap;
                            bool clash =
                                (Math.Abs(tryFirstXA - macroS11X) > Tolerance && otherPinXs.Any(px => Math.Abs(px - tryFirstXA) <= Tolerance)) ||
                                (Math.Abs(tryLastXB - macroS12X) > Tolerance && otherPinXs.Any(px => Math.Abs(px - tryLastXB) <= Tolerance)) ||
                                (Math.Abs(tryFirstXC - macroS21X) > Tolerance && otherPinXs.Any(px => Math.Abs(px - tryFirstXC) <= Tolerance)) ||
                                (Math.Abs(tryLastXD - macroS22X) > Tolerance && otherPinXs.Any(px => Math.Abs(px - tryLastXD) <= Tolerance));
                            if (!clash)
                            {
                                baseStationX = tryBase;
                                break;
                            }
                        }
                        lastStationEndX = baseStationX + (nE - 1) * stationStep + stationWidth;
                        boxRight = Math.Max(boxRight, SnapUp(lastStationEndX + 8.0, grid));
                    }
                    else
                    {
                        // Defensive rollback: never leave E-stop chains electrically disconnected!
                        RollbackSafetyMacro(page, result, macroInfo);
                        placedMacro = false;
                        if (!config.AllowMacroFallback)
                            throw new InvalidOperationException("Safety relay macro did not expose required dual-channel input pins.");
                    }
                }
                if (!placedMacro)
                {
                    PlaceCompactIndustrialSafetyRelay(page, result, config, ctrlTag, ctrlDesc,
                        boxLeft, boxBottom, boxRight, boxTop, supX, plan.Left);
                }

                // Upper-left dual-channel E-stop input chain strictly below top +24V supply rail.
                double trackBaseY = hasMacroInputPins ? Snap(relayTopY + 4.0, grid) : relayTopY;
                double busCh2Y = hasMacroInputPins ? Snap(relayTopY + 20.0, grid) : Snap(relayTopY + 8.0, grid);
                double busCh1Y = hasMacroInputPins ? Snap(relayTopY + 24.0, grid) : Snap(relayTopY + 16.0, grid);
                double termY = hasMacroInputPins ? Snap(relayTopY + 32.0, grid) : Snap(relayTopY + 28.0, grid);
                double cableY = Snap(termY + 12.0, grid);
                double fieldBoxBottom = Snap(cableY + 8.0, grid);
                double contactY = Snap(Math.Min(topRailY - 36.0, fieldBoxBottom + 20.0), grid);
                double loopTopY = Snap(Math.Min(topRailY - 20.0, contactY + 20.0), grid);
                double fieldBoxTop = Snap(Math.Min(topRailY - 8.0, loopTopY + 12.0), grid);

                bool anyTerminals = plan.EStops.Any(e => e.TerminalsCh1 != null && e.TerminalsCh1.Length == 2);
                var pageTerminals = new List<Terminal>();
                string stripTag = anyTerminals
                    ? ResolveStripTag(config, detail.PublicPlan.PageNumber, stripIndex, plan.StripPageCount) : null;

                double firstXA = 0.0, firstXC = 0.0, lastXB = 0.0, lastXD = 0.0;
                double prevXB = 0.0, prevXD = 0.0;

                for (int s = 0; s < nE; s++)
                {
                    var stop = plan.EStops[s];
                    double xA = Snap(baseStationX + s * stationStep, grid);
                    double xB = Snap(xA + laneGap, grid);
                    double xC = Snap(xA + ch2Offset, grid);
                    double xD = Snap(xC + laneGap, grid);
                    if (s == 0) { firstXA = xA; firstXC = xC; }
                    else
                    {
                        AddCorner(page, new PointD(prevXB, busCh1Y), true, true);
                        AddCorner(page, new PointD(xA, busCh1Y), false, true);
                        AddCorner(page, new PointD(prevXD, busCh2Y), true, true);
                        AddCorner(page, new PointD(xC, busCh2Y), false, true);
                    }
                    prevXB = xB;
                    prevXD = xD;
                    lastXB = xB;
                    lastXD = xD;

                    string stopTag = stop.DeviceTag.Trim();
                    string stopDesc = String.IsNullOrWhiteSpace(stop.Description) ? "急停" : stop.Description.Trim();

                    if (stop.TerminalsCh1 != null && stop.TerminalsCh1.Length == 2)
                    {
                        double[] xs = new[] { xA, xB, xC, xD };
                        string[] ids = new[]
                        {
                            stop.TerminalsCh1[0].Trim(), stop.TerminalsCh1[1].Trim(),
                            stop.TerminalsCh2[0].Trim(), stop.TerminalsCh2[1].Trim()
                        };
                        for (int k = 0; k < 4; k++)
                        {
                            var term = AddTerminal(page, stripTag, ids[k], new PointD(xs[k], termY),
                                TerminalKind.FeedThrough, description: stopDesc);
                            PointD up, down;
                            AlignVerticalTwoPin(term, xs[k], termY, null, null, out up, out down);
                            pageTerminals.Add(term);
                            result.Terminals.Add(term);
                        }
                    }

                    if (!String.IsNullOrWhiteSpace(stop.CableTag))
                    {
                        var crossings = new List<Tuple<double, string>>
                        {
                            Tuple.Create(xA, "1"),
                            Tuple.Create(xB, "2"),
                            Tuple.Create(xC, "3"),
                            Tuple.Create(xD, "4")
                        };
                        PlaceCableOverLanes(page, result, config, placedCableTags,
                            stop.CableTag, stop.CableType, stop.CablePartNumber,
                            stopDesc, cableY, crossings);
                    }

                    double estopLblOffset = 3.5;
                    double maxEstopLblW = Math.Max(8.5, laneGap - estopLblOffset - 1.5);
                    double estopLblH = maxEstopLblW < 12.0 ? 1.15 : 1.35;
                    string ch1DescWrapped = SafetyWrapTextToWidth(stopDesc + " CH1", maxEstopLblW, estopLblH, 2, "");
                    string ch2DescWrapped = SafetyWrapTextToWidth(stopDesc + " CH2", maxEstopLblW, estopLblH, 2, "");

                    var c1 = AddEmergencyStop(page, stopTag, new PointD(xA, contactY), ch1DescWrapped,
                        stop.PartNumber, stop.Channel1Pins, main: true);
                    PointD up1, down1;
                    AlignVerticalTwoPin(c1, xA, contactY, stop.Channel1Pins[0].Trim(), stop.Channel1Pins[1].Trim(), out up1, out down1);
                    if (String.IsNullOrWhiteSpace(stop.PartNumber)) MarkPending(c1, stopDesc + " CH1", new PointD(3, -4));
                    ArrangeRightLabels(c1, estopLblOffset, 6.5, 2.8, estopLblH, !String.IsNullOrWhiteSpace(stop.PartNumber));
                    result.Functions.Add(c1);

                    var c2 = AddEmergencyStop(page, stopTag, new PointD(xC, contactY), ch2DescWrapped,
                        null, stop.Channel2Pins, main: false);
                    PointD up2, down2;
                    AlignVerticalTwoPin(c2, xC, contactY, stop.Channel2Pins[0].Trim(), stop.Channel2Pins[1].Trim(), out up2, out down2);
                    ArrangeRightLabels(c2, estopLblOffset, 5.5, 2.8, estopLblH, false);
                    result.Functions.Add(c2);

                    AddCorner(page, new PointD(xA, loopTopY), true, false);
                    AddCorner(page, new PointD(xB, loopTopY), false, false);
                    AddCorner(page, new PointD(xC, loopTopY), true, false);
                    AddCorner(page, new PointD(xD, loopTopY), false, false);

                    // Widen cyan field box left edge >= 10 mm left of CH1 mushroom-head symbol while staying right of A1 supply drop.
                    double desiredLeft = SnapDown(xA - 12.0, grid);
                    double minLeftClearOfA1 = SnapUp(a1X + 8.0, grid);
                    double fieldLeft = s == 0 ? Math.Max(minLeftClearOfA1, desiredLeft) : desiredLeft;
                    if (xA - fieldLeft < 10.0) fieldLeft = SnapDown(xA - 10.0, grid);
                    double fieldRight = Snap(xD + 8.0, grid);
                    PlaceBoxedFieldZone(page, config, stop.Location,
                        fieldLeft, fieldBoxBottom, fieldRight, fieldBoxTop, stopDesc);
                }

                // Route macro real pins onto E-stop chain via non-colliding orthogonal doglegs,
                // or place procedural compact relay DCP pins directly aligned with lanes.
                if (hasMacroInputPins)
                {
                    ConnectPinToLane(page, macroS11X, firstXA, trackBaseY);
                    ConnectPinToLane(page, macroS12X, lastXB, Snap(trackBaseY + grid, grid));
                    ConnectPinToLane(page, macroS21X, firstXC, Snap(trackBaseY + 2.0 * grid, grid));
                    ConnectPinToLane(page, macroS22X, lastXD, Snap(trackBaseY + 3.0 * grid, grid));
                }
                else
                {
                    PlaceBoxPin(page, result, ctrlTag, config.SupplyPins[0].Trim(), new PointD(a1X, relayTopY), true);
                    PlaceBoxPin(page, result, ctrlTag, relayInPins[0], new PointD(firstXA, relayTopY), true);
                    PlaceBoxPin(page, result, ctrlTag, relayInPins[1], new PointD(lastXB, relayTopY), true);
                    PlaceBoxPin(page, result, ctrlTag, relayInPins[2], new PointD(firstXC, relayTopY), true);
                    PlaceBoxPin(page, result, ctrlTag, relayInPins[3], new PointD(lastXD, relayTopY), true);
                    PlaceBoxPin(page, result, ctrlTag, config.SupplyPins[1].Trim(), new PointD(a2X, relayBottomY), false);
                }

                // Bottom-left 0V return straight down from real A2 pin X.
                double zeroIpY = SnapUp(plan.Bottom + 32.0, grid);
                if (zeroIpY > relayBottomY - 16.0) zeroIpY = SnapUp(plan.Bottom + 12.0, grid);
                var ipZero = AddInterruptionDown(page, config.ZeroNet.Trim(), new PointD(a2X, zeroIpY));
                result.Interruptions.Add(ipZero);
                result.Ports["controller.zero"] = ipZero.Location;
                AddWireNumber(page, config.ZeroNet.Trim(), new PointD(a2X, Snap((relayBottomY + zeroIpY) / 2.0, grid)));

                // Bottom-middle EDM + Reset U-loop wired directly to real macro reset pins (S33/S34 or S34/S52) when present.
                if (!String.IsNullOrWhiteSpace(config.ResetButtonTag) || plan.EdmContacts.Length > 0)
                {
                    double edmFeedX = Snap(a2X + 24.0, grid);
                    double edmRetX = Snap(Math.Min(boxRight - 8.0, edmFeedX + 44.0), grid);
                    double edmPinY = relayBottomY;
                    if (placedMacro)
                    {
                        ResolveMacroResetPins(macroInfo, config, edmFeedX, edmRetX, relayBottomY,
                            out edmFeedX, out edmRetX, out edmPinY);
                    }
                    else
                    {
                        PlaceBoxPin(page, result, ctrlTag, config.ResetLoopPins[0].Trim(), new PointD(edmFeedX, relayBottomY), false);
                        PlaceBoxPin(page, result, ctrlTag, config.ResetLoopPins[1].Trim(), new PointD(edmRetX, relayBottomY), false);
                    }

                    var loopItems = new List<Tuple<bool, string, string, string[], string>>();
                    if (!String.IsNullOrWhiteSpace(config.ResetButtonTag))
                    {
                        loopItems.Add(Tuple.Create(true, config.ResetButtonTag.Trim(), "安全手动复位",
                            config.ResetButtonPins, config.ResetButtonPart));
                    }
                    for (int i = 0; i < plan.EdmContacts.Length; i++)
                    {
                        var edm = plan.EdmContacts[i];
                        string edmDesc = String.IsNullOrWhiteSpace(edm.Description) ? "EDM 强制导向反馈" : edm.Description.Trim();
                        loopItems.Add(Tuple.Create(false, edm.ContactorTag.Trim(), edmDesc, edm.Pins, (string)null));
                    }

                    double edmBottomY = SnapUp(plan.Bottom + 8.0, grid);
                    double availEdmH = edmPinY - edmBottomY;
                    double stepY = availEdmH >= 60.0 ? SnapUp(20.0, grid) : SnapUp(16.0, grid);
                    int maxPerLeg = Math.Max(1, (int)Math.Floor((availEdmH - 20.0) / stepY));
                    int rightCount = Math.Min(loopItems.Count, maxPerLeg);
                    int leftCount = loopItems.Count - rightCount;

                    AddCorner(page, new PointD(edmFeedX, edmBottomY), true, true);
                    AddCorner(page, new PointD(edmRetX, edmBottomY), false, true);

                    bool rightLabelsOnRightLeg = (edmRetX - edmFeedX) < 28.0;
                    for (int i = 0; i < rightCount; i++)
                    {
                        var item = loopItems[i];
                        double cy = Snap(edmPinY - 16.0 - i * stepY, grid);
                        PlaceEdmOrResetContact(page, result, item.Item1, item.Item2, item.Item3, item.Item4, item.Item5,
                            edmRetX, cy, rightLabelsOnRightLeg);
                    }
                    for (int i = 0; i < leftCount; i++)
                    {
                        var item = loopItems[rightCount + i];
                        double cy = Snap(edmPinY - 16.0 - i * stepY, grid);
                        PlaceEdmOrResetContact(page, result, item.Item1, item.Item2, item.Item3, item.Item4, item.Item5, edmFeedX, cy);
                    }
                }

                // Right-side vertical safety output contacts fed by top horizontal +24V rail.
                var sharedRailDrops = new List<double> { a1X };
                double outAreaLeft = SnapUp(boxRight + 20.0, grid);
                double outAreaRight = SnapDown(plan.Right - 8.0, grid);
                double outContactY = SnapDown(topRailY - 40.0, grid);
                double stoIpY = SnapDown(outContactY - 48.0, grid);
                string supplyNet = config.SupplyNet.Trim();

                if (nOut > 0)
                {
                    if (outAreaRight - outAreaLeft < (nOut - 1) * 20.0 + 16.0)
                        outAreaLeft = SnapUp(boxRight + 12.0, grid);
                    double outMargin = (outAreaRight - outAreaLeft) >= (nOut - 1) * 20.0 + 16.0 ? 8.0 : 4.0;
                    double[] outXs = AutoColumns(outAreaLeft, outAreaRight, nOut, grid, 16.0, 44.0, outMargin);

                    int colIdx = 0;
                    for (int zIdx = 0; zIdx < detail.OutputZones.Count; zIdx++)
                    {
                        var zone = detail.OutputZones[zIdx];
                        string feed1 = String.IsNullOrWhiteSpace(zone.OutputFeed1Net) ? supplyNet : zone.OutputFeed1Net.Trim();
                        string feed2 = String.IsNullOrWhiteSpace(zone.OutputFeed2Net) ? supplyNet : zone.OutputFeed2Net.Trim();
                        string sto1 = zone.Sto1Net.Trim();
                        string sto2 = zone.Sto2Net.Trim();
                        bool isStar = zone.TargetCount >= 2;

                        double x1 = outXs[colIdx++];
                        double x2 = outXs[colIdx++];

                        string zoneCap = zone.ZoneName.Trim();
                        if (zone.TargetDescriptions != null && zone.TargetDescriptions.Length > 0)
                        {
                            var nonEmpty = zone.TargetDescriptions.Where(t => !String.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToArray();
                            if (nonEmpty.Length > 0)
                                zoneCap = zoneCap + " (" + String.Join("/", nonEmpty) + ")";
                        }
                        var zLbl = AddZoneLabel(page, zoneCap, new PointD((x1 + x2) / 2.0, Math.Min(plan.Top - 2.0, topRailY + 8.0)), 1.5);
                        zLbl.Justification = G.TextBase.JustificationType.TopCenter;

                        DrawR05OutputContactLane(page, result, grid, ctrlTag, zone.Channel1OutputPins,
                            feed1, supplyNet, sto1, isStar, zone.ZoneName.Trim() + " STO CH1",
                            x1, topRailY, outContactY, stoIpY, sharedRailDrops);
                        DrawR05OutputContactLane(page, result, grid, ctrlTag, zone.Channel2OutputPins,
                            feed2, supplyNet, sto2, isStar, zone.ZoneName.Trim() + " STO CH2",
                            x2, topRailY, outContactY, stoIpY, sharedRailDrops);
                    }

                    if (hasAux)
                    {
                        double auxX = outXs[colIdx++];
                        string auxNet = config.AuxMonitorNet.Trim();
                        DrawR05OutputContactLane(page, result, grid, ctrlTag, config.AuxMonitorPins,
                            supplyNet, supplyNet, auxNet, false, "安全状态监控",
                            auxX, topRailY, outContactY, stoIpY, sharedRailDrops);
                        result.Ports["aux.monitor"] = new PointD(auxX, stoIpY);
                    }
                }

                // Draw top horizontal +24V supply rail spanning from railFeedX to rightmost shared contact lane.
                var orderedDrops = sharedRailDrops.Distinct().OrderBy(x => x).ToArray();
                var ipSup = AddInterruptionLeft(page, supplyNet, new PointD(railFeedX, topRailY));
                result.Interruptions.Add(ipSup);
                result.Ports["controller.supply"] = ipSup.Location;
                for (int i = 0; i < orderedDrops.Length; i++)
                {
                    var pt = new PointD(orderedDrops[i], topRailY);
                    if (i == orderedDrops.Length - 1)
                        AddCorner(page, pt, false, false);
                    else
                        AddTee(page, pt, TeeStem.Down);
                }
                AddWireNumber(page, supplyNet, new PointD(a1X, Snap((topRailY + relayTopY) / 2.0, grid)));

                // Bottom-right bordered safety engineering note box matching R05 layout.
                double noteLeft = SnapUp(Math.Max(boxRight + 16.0, outAreaLeft - 8.0), grid);
                double noteRight = SnapDown(plan.Right - 4.0, grid);
                double noteBottom = SnapUp(plan.Bottom + 8.0, grid);
                double noteTop = SnapDown(Math.Min(stoIpY - 24.0, noteBottom + 56.0), grid);
                PlaceR05SafetyNoteBox(page, config, plan, detail.OutputZones, noteLeft, noteBottom, noteRight, noteTop);

                if (pageTerminals.Count > 0)
                {
                    var strip = FinalizeTerminalStrip(page, stripTag, pageTerminals,
                        config.FeedTerminalPart, null, config.EarthTerminalPart, "安全回路端子排");
                    strips.Add(strip);
                    stripIndex++;
                }

                return result;
            }

            private static void DrawR05OutputContactLane(Page page, CircuitBlockResult result, double grid,
                string ownerTag, string[] contactPins, string feedNet, string railSupplyNet,
                string stoNet, bool isStar, string description,
                double x, double topRailY, double contactY, double stoIpY, List<double> sharedRailDrops)
            {
                if (String.Equals(feedNet, railSupplyNet, StringComparison.OrdinalIgnoreCase))
                {
                    sharedRailDrops.Add(x);
                }
                else
                {
                    var ipFeed = AddInterruptionUp(page, feedNet, new PointD(x, SnapDown(topRailY - 12.0, grid)));
                    result.Interruptions.Add(ipFeed);
                }

                var contact = AddContactNO(page, ownerTag, new PointD(x, contactY), description, contactPins);
                PointD up, down;
                AlignVerticalTwoPin(contact, x, contactY, contactPins[0].Trim(), contactPins[1].Trim(), out up, out down);
                ArrangeLeftLabels(contact, -6.5, 6.0, 2.6, 1.4);
                var ipSto = AddInterruptionDown(page, stoNet, new PointD(x, stoIpY), isStar);
                AddWireNumber(page, feedNet, new PointD(x, Snap((topRailY + up.Y) / 2.0, grid)));
                AddWireNumber(page, stoNet, new PointD(x, Snap((down.Y + stoIpY) / 2.0, grid)));

                result.Functions.Add(contact);
                result.Interruptions.Add(ipSto);
                result.Ports["sto:" + stoNet] = ipSto.Location;
            }

            private static CircuitBlockResult DrawCombinedPage(Page page, SafetySystemConfig config,
                ResolvedPlan plan, PlannedPageDetail detail, HashSet<string> placedCableTags,
                List<TerminalStrip> strips, ref int stripIndex)
            {
                if (config.UseR05CompactLayout && config.ControllerKind == SafetyControllerKind.SafetyRelay)
                    return DrawR05CompactCombinedPage(page, config, plan, detail, placedCableTags, strips, ref stripIndex);

                var result = new CircuitBlockResult();
                double grid = plan.Grid;
                double boxBottom = Snap(plan.Bottom + 84.0, grid);
                double boxTop = Snap(boxBottom + 24.0, grid);
                double boxLeft = Snap(plan.Left + 12.0, grid);
                double boxRight = Snap(plan.Right - 12.0, grid);
                if (boxTop > plan.Top - 108.0)
                {
                    boxTop = SnapDown(plan.Top - 108.0, grid);
                    boxBottom = SnapDown(boxTop - 24.0, grid);
                }

                string ctrlTag = config.ControllerTag.Trim();
                string ctrlDesc = String.IsNullOrWhiteSpace(config.ControllerDescription)
                    ? "安全继电器" : config.ControllerDescription.Trim();
                PlaceStyledDeviceBox(page, result, ctrlTag, boxLeft, boxBottom, boxRight, boxTop,
                    ctrlDesc, config.ControllerPartNumber, true);

                // Upper-left: 1..3 side-by-side dual-channel E-stop U-loops chained in series (CH1 = S11..S12, CH2 = S21..S22).
                double busCh2Y = Snap(boxTop + 8.0, grid);
                double busCh1Y = Snap(boxTop + 16.0, grid);
                double termY = Snap(boxTop + 32.0, grid);
                double cableY = Snap(boxTop + 44.0, grid);
                double fieldBoxBottom = Snap(boxTop + 52.0, grid);
                double contactY = Snap(boxTop + 68.0, grid);
                double loopTopY = Snap(Math.Min(plan.Top - 16.0, boxTop + 88.0), grid);
                double fieldBoxTop = Snap(Math.Min(plan.Top - 4.0, loopTopY + 16.0), grid);

                bool anyTerminals = plan.EStops.Any(e => e.TerminalsCh1 != null && e.TerminalsCh1.Length == 2);
                var pageTerminals = new List<Terminal>();
                string stripTag = anyTerminals
                    ? ResolveStripTag(config, detail.PublicPlan.PageNumber, stripIndex, plan.StripPageCount) : null;

                double baseStationX = Snap(boxLeft + (plan.EStops.Length == 1 ? 36.0 : 12.0), grid);
                double ch2Offset = plan.EStops.Length == 1 ? 48.0 : 24.0;
                double stationStep = SnapUp(ch2Offset + 28.0, grid);
                double firstXA = 0.0, firstXC = 0.0, lastXB = 0.0, lastXD = 0.0;
                double prevXB = 0.0, prevXD = 0.0;

                for (int s = 0; s < plan.EStops.Length; s++)
                {
                    var stop = plan.EStops[s];
                    double xA = Snap(baseStationX + s * stationStep, grid);
                    double xB = Snap(xA + 12.0, grid);
                    double xC = Snap(xA + ch2Offset, grid);
                    double xD = Snap(xC + 12.0, grid);
                    if (s == 0) { firstXA = xA; firstXC = xC; }
                    else
                    {
                        // Series jumpers from previous station return to this station entry.
                        AddCorner(page, new PointD(prevXB, busCh1Y), true, true);
                        AddCorner(page, new PointD(xA, busCh1Y), false, true);
                        AddCorner(page, new PointD(prevXD, busCh2Y), true, true);
                        AddCorner(page, new PointD(xC, busCh2Y), false, true);
                    }
                    prevXB = xB;
                    prevXD = xD;
                    lastXB = xB;
                    lastXD = xD;

                    string stopTag = stop.DeviceTag.Trim();
                    string stopDesc = String.IsNullOrWhiteSpace(stop.Description) ? "急停" : stop.Description.Trim();

                    if (stop.TerminalsCh1 != null && stop.TerminalsCh1.Length == 2)
                    {
                        double[] xs = new[] { xA, xB, xC, xD };
                        string[] ids = new[]
                        {
                            stop.TerminalsCh1[0].Trim(), stop.TerminalsCh1[1].Trim(),
                            stop.TerminalsCh2[0].Trim(), stop.TerminalsCh2[1].Trim()
                        };
                        for (int k = 0; k < 4; k++)
                        {
                            var term = AddTerminal(page, stripTag, ids[k], new PointD(xs[k], termY),
                                TerminalKind.FeedThrough, description: stopDesc);
                            PointD up, down;
                            AlignVerticalTwoPin(term, xs[k], termY, null, null, out up, out down);
                            pageTerminals.Add(term);
                            result.Terminals.Add(term);
                        }
                    }

                    if (!String.IsNullOrWhiteSpace(stop.CableTag))
                    {
                        var crossings = new List<Tuple<double, string>>
                        {
                            Tuple.Create(xA, "1"),
                            Tuple.Create(xB, "2"),
                            Tuple.Create(xC, "3"),
                            Tuple.Create(xD, "4")
                        };
                        PlaceCableOverLanes(page, result, config, placedCableTags,
                            stop.CableTag, stop.CableType, stop.CablePartNumber,
                            stopDesc, cableY, crossings);
                    }

                    var c1 = AddEmergencyStop(page, stopTag, new PointD(xA, contactY), stopDesc + " CH1",
                        stop.PartNumber, stop.Channel1Pins, main: true);
                    PointD up1, down1;
                    AlignVerticalTwoPin(c1, xA, contactY, stop.Channel1Pins[0].Trim(), stop.Channel1Pins[1].Trim(), out up1, out down1);
                    if (String.IsNullOrWhiteSpace(stop.PartNumber)) MarkPending(c1, stopDesc + " CH1", new PointD(3, -4));
                    ArrangeLeftLabels(c1, -13.0, 7.5, 2.6, 1.4);
                    result.Functions.Add(c1);

                    var c2 = AddEmergencyStop(page, stopTag, new PointD(xC, contactY), stopDesc + " CH2",
                        null, stop.Channel2Pins, main: false);
                    PointD up2, down2;
                    AlignVerticalTwoPin(c2, xC, contactY, stop.Channel2Pins[0].Trim(), stop.Channel2Pins[1].Trim(), out up2, out down2);
                    ArrangeLeftLabels(c2, -13.0, 7.5, 2.6, 1.4);
                    result.Functions.Add(c2);

                    // Top U-loop return per channel.
                    AddCorner(page, new PointD(xA, loopTopY), true, false);
                    AddCorner(page, new PointD(xB, loopTopY), false, false);
                    AddCorner(page, new PointD(xC, loopTopY), true, false);
                    AddCorner(page, new PointD(xD, loopTopY), false, false);

                    double fieldLeft = plan.EStops.Length == 1
                        ? Snap(Math.Max(plan.Left + 4.0, xA - 36.0), grid)
                        : Snap(Math.Max(plan.Left + 4.0, xA - 12.0), grid);
                    PlaceBoxedFieldZone(page, config, stop.Location,
                        fieldLeft, fieldBoxBottom,
                        Snap(xD + 8.0, grid), fieldBoxTop,
                        stopDesc);
                }

                // Relay dual-channel input pins (configured RelayInputPins -> CH1/CH2 chain endpoints).
                string[] combRelayPins = plan.RelayInputPins ?? ResolveRelayInputPins(config);
                PlaceBoxPin(page, result, ctrlTag, combRelayPins[0], new PointD(firstXA, boxTop), true);
                PlaceBoxPin(page, result, ctrlTag, combRelayPins[1], new PointD(lastXB, boxTop), true);
                PlaceBoxPin(page, result, ctrlTag, combRelayPins[2], new PointD(firstXC, boxTop), true);
                PlaceBoxPin(page, result, ctrlTag, combRelayPins[3], new PointD(lastXD, boxTop), true);

                // Upper-middle: Controller power supply (A1 / A2).
                double sup1X = Snap(lastXD + 24.0, grid);
                double sup2X = Snap(sup1X + 24.0, grid);
                PlaceBoxPin(page, result, ctrlTag, config.SupplyPins[0].Trim(), new PointD(sup1X, boxTop), true);
                PlaceBoxPin(page, result, ctrlTag, config.SupplyPins[1].Trim(), new PointD(sup2X, boxTop), true);
                double supIpY = Snap(boxTop + 28.0, grid);
                var ipSup = AddInterruptionUp(page, config.SupplyNet.Trim(), new PointD(sup1X, supIpY));
                var ipZero = AddInterruptionUp(page, config.ZeroNet.Trim(), new PointD(sup2X, supIpY));
                result.Interruptions.Add(ipSup);
                result.Interruptions.Add(ipZero);
                result.Ports["controller.supply"] = ipSup.Location;
                result.Ports["controller.zero"] = ipZero.Location;
                AddWireNumber(page, config.SupplyNet.Trim(), new PointD(sup1X, Snap(boxTop + 16.0, grid)));
                AddWireNumber(page, config.ZeroNet.Trim(), new PointD(sup2X, Snap(boxTop + 16.0, grid)));

                // Upper-right: EDM + Reset feedback loop (S33 / S34).
                if (!String.IsNullOrWhiteSpace(config.ResetButtonTag) || plan.EdmContacts.Length > 0)
                {
                    double loopFeedX = Snap(sup2X + 32.0, grid);
                    double loopRetX = Snap(Math.Min(boxRight - 16.0, loopFeedX + 44.0), grid);
                    DrawEdmResetLoopOnRelay(page, result, config, plan, ctrlTag, loopFeedX, loopRetX, boxTop);
                }

                // Lower region: Output zones + optional AuxMonitor + WarningBox.
                DrawRelayLowerOutputsAndWarning(page, result, config, plan, detail.OutputZones,
                    boxLeft, boxBottom, boxRight);

                if (pageTerminals.Count > 0)
                {
                    var strip = FinalizeTerminalStrip(page, stripTag, pageTerminals,
                        config.FeedTerminalPart, null, config.EarthTerminalPart, "安全回路端子排");
                    strips.Add(strip);
                    stripIndex++;
                }

                return result;
            }

            private static CircuitBlockResult DrawInputsPage(Page page, SafetySystemConfig config,
                ResolvedPlan plan, PlannedPageDetail detail, HashSet<string> placedCableTags,
                List<TerminalStrip> strips, ref int stripIndex)
            {
                var result = new CircuitBlockResult();
                double grid = plan.Grid;
                double usableH = plan.Top - plan.Bottom;
                bool compactH = usableH < 176.0;

                double busCh1Y = SnapDown(plan.Top - 12.0, grid);
                double busCh2Y = SnapDown(busCh1Y - 12.0, grid);
                double auxTopY = SnapDown(busCh2Y - 12.0, grid);
                double termY = SnapDown(auxTopY - (compactH ? 12.0 : 20.0), grid);
                double cableY = SnapDown(termY - (compactH ? 12.0 : 16.0), grid);
                double fieldBoxTop = SnapDown(cableY - 8.0, grid);
                double fieldContactY = SnapDown(fieldBoxTop - (compactH ? 16.0 : 24.0), grid);
                double loopReturnY = SnapDown(fieldContactY - (compactH ? 20.0 : 28.0), grid);
                double fieldBoxBottom = SnapDown(Math.Max(plan.Bottom + 20.0, loopReturnY - 12.0), grid);
                double auxExitY = SnapDown(Math.Max(plan.Bottom + 8.0, fieldBoxBottom - 12.0), grid);

                // Compute horizontal X origins for every item on this page with guaranteed non-overlap.
                var items = detail.InputItems;
                bool hasLightCurtain = items.Any(it => it.Kind == InputItemKind.LightCurtain);
                bool hasDryItems = items.Any(it => it.Kind == InputItemKind.EmergencyStop || it.Kind == InputItemKind.SafetyDoor);
                const double itemGap = 16.0;
                double dryRightClearance = (hasDryItems && hasLightCurtain) ? 20.0 : 0.0;
                double totalWidth = items.Sum(it => it.WidthMm) + Math.Max(0, items.Count - 1) * itemGap + dryRightClearance;
                double usableLeft = SnapUp(plan.Left + 20.0, grid);
                double usableRight = SnapDown(plan.Right - 20.0, grid);
                double startX = Snap(Math.Max(usableLeft, (usableLeft + usableRight - totalWidth) / 2.0), grid);

                var pageTerminals = new List<Terminal>();
                bool pageNeedsStrip = items.Any(it =>
                    it.Kind == InputItemKind.LightCurtain ||
                    (it.EStop != null && it.EStop.TerminalsCh1 != null && it.EStop.TerminalsCh1.Length == 2) ||
                    (it.Door != null && it.Door.TerminalsCh1 != null && it.Door.TerminalsCh1.Length == 2));
                string stripTag = pageNeedsStrip
                    ? ResolveStripTag(config, detail.PublicPlan.PageNumber, stripIndex, plan.StripPageCount) : null;
                var usedTerminalNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var it in items)
                {
                    if (it.EStop != null && it.EStop.TerminalsCh1 != null)
                        foreach (string t in it.EStop.TerminalsCh1.Concat(it.EStop.TerminalsCh2)) usedTerminalNumbers.Add(t.Trim());
                    if (it.Door != null && it.Door.TerminalsCh1 != null)
                        foreach (string t in it.Door.TerminalsCh1.Concat(it.Door.TerminalsCh2)) usedTerminalNumbers.Add(t.Trim());
                }
                int autoTermSeq = 1;

                // Track dry-contact CH1 and CH2 series entry/exit X positions.
                var dryCh1Pairs = new List<Tuple<double, double>>();
                var dryCh2Pairs = new List<Tuple<double, double>>();
                double dryRightMostX = startX;

                double cursorX = startX;
                bool insertedDryGap = false;
                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    if (item.Kind == InputItemKind.LightCurtain && hasDryItems && !insertedDryGap)
                    {
                        cursorX = Snap(cursorX + dryRightClearance, grid);
                        insertedDryGap = true;
                    }
                    double slotLeft = Snap(cursorX, grid);
                    if (item.Kind == InputItemKind.EmergencyStop)
                    {
                        DrawDryStationOnInputsPage(page, result, config, placedCableTags,
                            item.EStop.DeviceTag.Trim(),
                            String.IsNullOrWhiteSpace(item.EStop.Description) ? "急停按钮" : item.EStop.Description.Trim(),
                            item.EStop.PartNumber, item.EStop.Location,
                            true, item.EStop.Channel1Pins, item.EStop.Channel2Pins,
                            item.EStop.TerminalsCh1, item.EStop.TerminalsCh2,
                            item.EStop.AuxMonitorPins, item.EStop.AuxMonitorPositiveNet, item.EStop.AuxMonitorDiNet,
                            false, null, null, null, null, null,
                            item.EStop.CableTag, item.EStop.CableType, item.EStop.CablePartNumber,
                            slotLeft, auxTopY, termY, cableY, fieldBoxTop, fieldContactY, loopReturnY, fieldBoxBottom, auxExitY,
                            stripTag, pageTerminals, usedTerminalNumbers, ref autoTermSeq,
                            dryCh1Pairs, dryCh2Pairs);
                        dryRightMostX = Math.Max(dryRightMostX, slotLeft + item.WidthMm);
                    }
                    else if (item.Kind == InputItemKind.SafetyDoor)
                    {
                        DrawDryStationOnInputsPage(page, result, config, placedCableTags,
                            item.Door.DeviceTag.Trim(),
                            String.IsNullOrWhiteSpace(item.Door.Description) ? "安全门开关" : item.Door.Description.Trim(),
                            item.Door.PartNumber, item.Door.Location,
                            false, item.Door.Channel1Pins, item.Door.Channel2Pins,
                            item.Door.TerminalsCh1, item.Door.TerminalsCh2,
                            null, null, null,
                            item.Door.HasGuardLock, item.Door.LockCoilPins, item.Door.LockUnlockDoNet,
                            item.Door.LockCommonNet, item.Door.LockFeedbackPins, item.Door.LockFeedbackDiNet,
                            item.Door.CableTag, item.Door.CableType, item.Door.CablePartNumber,
                            slotLeft, auxTopY, termY, cableY, fieldBoxTop, fieldContactY, loopReturnY, fieldBoxBottom, auxExitY,
                            stripTag, pageTerminals, usedTerminalNumbers, ref autoTermSeq,
                            dryCh1Pairs, dryCh2Pairs);
                        dryRightMostX = Math.Max(dryRightMostX, slotLeft + item.WidthMm);
                    }
                    else
                    {
                        DrawLightCurtainOnInputsPage(page, result, config, placedCableTags,
                            item.LightCurtain, slotLeft, busCh1Y, termY, cableY, fieldBoxTop, fieldBoxBottom,
                            stripTag, pageTerminals, usedTerminalNumbers, ref autoTermSeq);
                    }
                    cursorX = Snap(slotLeft + item.WidthMm + itemGap, grid);
                }

                // Wire horizontal series CH1 and CH2 buses across all dry-contact stations on this page.
                if (dryCh1Pairs.Count > 0)
                {
                    int idx = detail.DryChainIndex;
                    string chainPrefix = String.IsNullOrWhiteSpace(plan.ChainNetPrefix) ? "SAFETY" : plan.ChainNetPrefix;
                    string ch1InNet = idx == 0 ? plan.ChainCh1FeedNet : chainPrefix + "_CH1_P" + idx.ToString(CultureInfo.InvariantCulture);
                    string ch1OutNet = idx == plan.DryChainPageCount - 1 ? plan.ChainCh1ReturnNet
                        : chainPrefix + "_CH1_P" + (idx + 1).ToString(CultureInfo.InvariantCulture);
                    string ch2InNet = idx == 0 ? plan.ChainCh2FeedNet : chainPrefix + "_CH2_P" + idx.ToString(CultureInfo.InvariantCulture);
                    string ch2OutNet = idx == plan.DryChainPageCount - 1 ? plan.ChainCh2ReturnNet
                        : chainPrefix + "_CH2_P" + (idx + 1).ToString(CultureInfo.InvariantCulture);

                    double leftIpX = Snap(plan.Left + 8.0, grid);
                    double rightIpX = hasLightCurtain
                        ? Snap(dryRightMostX + 8.0, grid)
                        : Snap(plan.Right - 8.0, grid);

                    var ipCh1In = AddInterruptionLeft(page, ch1InNet, new PointD(leftIpX, busCh1Y));
                    var ipCh1Out = AddInterruptionRight(page, ch1OutNet, new PointD(rightIpX, busCh1Y));
                    var ipCh2In = AddInterruptionLeft(page, ch2InNet, new PointD(leftIpX, busCh2Y));
                    var ipCh2Out = AddInterruptionRight(page, ch2OutNet, new PointD(rightIpX, busCh2Y));
                    result.Interruptions.Add(ipCh1In);
                    result.Interruptions.Add(ipCh1Out);
                    result.Interruptions.Add(ipCh2In);
                    result.Interruptions.Add(ipCh2Out);
                    result.Ports["chain.ch1.in"] = ipCh1In.Location;
                    result.Ports["chain.ch1.out"] = ipCh1Out.Location;
                    result.Ports["chain.ch2.in"] = ipCh2In.Location;
                    result.Ports["chain.ch2.out"] = ipCh2Out.Location;

                    AddWireNumber(page, ch1InNet, new PointD(Snap(leftIpX + 8.0, grid), busCh1Y));
                    AddWireNumber(page, ch1OutNet, new PointD(Snap(rightIpX - 8.0, grid), busCh1Y));
                    AddWireNumber(page, ch2InNet, new PointD(Snap(leftIpX + 8.0, grid), busCh2Y));
                    AddWireNumber(page, ch2OutNet, new PointD(Snap(rightIpX - 8.0, grid), busCh2Y));

                    for (int k = 0; k < dryCh1Pairs.Count; k++)
                    {
                        AddCorner(page, new PointD(dryCh1Pairs[k].Item1, busCh1Y), false, false);
                        AddCorner(page, new PointD(dryCh1Pairs[k].Item2, busCh1Y), true, false);
                        AddCorner(page, new PointD(dryCh2Pairs[k].Item1, busCh2Y), false, false);
                        AddCorner(page, new PointD(dryCh2Pairs[k].Item2, busCh2Y), true, false);
                    }
                }

                if (pageTerminals.Count > 0)
                {
                    var strip = FinalizeTerminalStrip(page, stripTag, pageTerminals,
                        config.FeedTerminalPart, null, config.EarthTerminalPart, "安全输入端子排");
                    strips.Add(strip);
                    stripIndex++;
                }

                return result;
            }

            private static string NextAutoTerminal(HashSet<string> used, ref int seq)
            {
                while (true)
                {
                    string candidate = seq.ToString(CultureInfo.InvariantCulture);
                    seq++;
                    if (used.Add(candidate)) return candidate;
                }
            }

            private static void DrawDryStationOnInputsPage(Page page, CircuitBlockResult result,
                SafetySystemConfig config, HashSet<string> placedCableTags,
                string deviceTag, string description, string partNumber, string location,
                bool isEStop, string[] ch1Pins, string[] ch2Pins,
                string[] terminalsCh1, string[] terminalsCh2,
                string[] auxPins, string auxPosNet, string auxDiNet,
                bool hasGuardLock, string[] lockCoilPins, string lockUnlockDoNet, string lockCommonNet,
                string[] lockFbPins, string lockFbDiNet,
                string cableTag, string cableType, string cablePartNumber,
                double slotLeft, double auxTopY, double termY, double cableY,
                double fieldBoxTop, double fieldContactY, double loopReturnY, double fieldBoxBottom, double auxExitY,
                string stripTag, List<Terminal> pageTerminals, HashSet<string> usedTerminals, ref int autoTermSeq,
                List<Tuple<double, double>> dryCh1Pairs, List<Tuple<double, double>> dryCh2Pairs)
            {
                double grid = config.GridMm;
                double xA = Snap(slotLeft + 4.0, grid);
                double xB = Snap(xA + 12.0, grid);
                double xC = Snap(xB + 12.0, grid);
                double xD = Snap(xC + 12.0, grid);
                double rightMostX = xD;

                dryCh1Pairs.Add(Tuple.Create(xA, xB));
                dryCh2Pairs.Add(Tuple.Create(xC, xD));

                var cableCrossings = new List<Tuple<double, string>>
                {
                    Tuple.Create(xA, "1"),
                    Tuple.Create(xB, "2"),
                    Tuple.Create(xC, "3"),
                    Tuple.Create(xD, "4")
                };

                bool hasTerms = terminalsCh1 != null && terminalsCh1.Length == 2 &&
                                terminalsCh2 != null && terminalsCh2.Length == 2;
                if (hasTerms)
                {
                    double[] xs = new[] { xA, xB, xC, xD };
                    string[] ids = new[]
                    {
                        terminalsCh1[0].Trim(), terminalsCh1[1].Trim(),
                        terminalsCh2[0].Trim(), terminalsCh2[1].Trim()
                    };
                    for (int k = 0; k < 4; k++)
                    {
                        var term = AddTerminal(page, stripTag, ids[k], new PointD(xs[k], termY),
                            TerminalKind.FeedThrough, description: description);
                        PointD up, down;
                        AlignVerticalTwoPin(term, xs[k], termY, null, null, out up, out down);
                        pageTerminals.Add(term);
                        result.Terminals.Add(term);
                    }
                }

                // CH1 contact (main function) on lane xA -> U-turn at loopReturnY -> up lane xB.
                string ch1DescWrapped = SafetyWrapTextToWidth(description + " CH1", 12.0, 1.3, 2, "");
                string ch2DescWrapped = SafetyWrapTextToWidth(description + " CH2", 7.5, 1.15, 2, "");
                Function c1 = isEStop
                    ? AddEmergencyStop(page, deviceTag, new PointD(xA, fieldContactY), ch1DescWrapped,
                        partNumber, ch1Pins, main: true)
                    : PlaceDevice(page, deviceTag, "IEC_symbol", "O", 0, new PointD(xA, fieldContactY),
                        ch1DescWrapped, partNumber, ch1Pins, main: true);
                PointD up1, down1;
                AlignVerticalTwoPin(c1, xA, fieldContactY, ch1Pins[0].Trim(), ch1Pins[1].Trim(), out up1, out down1);
                if (String.IsNullOrWhiteSpace(partNumber)) MarkPending(c1, description, new PointD(3, -5));
                ArrangeLeftLabels(c1, isEStop ? -11.0 : -5.5, 4.5, 2.5, 1.3);
                result.Functions.Add(c1);
                AddCorner(page, new PointD(xA, loopReturnY), true, true);
                AddCorner(page, new PointD(xB, loopReturnY), false, true);

                // CH2 contact (auxiliary function of same device) on lane xC -> U-turn at loopReturnY -> up lane xD.
                // Keep CH2 label strictly between xC and xD (right of xC for E-stops so it clears xB and mushroom head).
                Function c2 = isEStop
                    ? AddEmergencyStop(page, deviceTag, new PointD(xC, fieldContactY), ch2DescWrapped,
                        null, ch2Pins, main: false)
                    : PlaceDevice(page, deviceTag, "IEC_symbol", "O", 0, new PointD(xC, fieldContactY),
                        ch2DescWrapped, null, ch2Pins, main: false);
                PointD up2, down2;
                AlignVerticalTwoPin(c2, xC, fieldContactY, ch2Pins[0].Trim(), ch2Pins[1].Trim(), out up2, out down2);
                if (isEStop)
                    ArrangeRightLabels(c2, 3.5, 4.5, 2.4, 1.15, false);
                else
                    ArrangeLeftLabels(c2, -3.5, 4.5, 2.4, 1.15);
                result.Functions.Add(c2);
                AddCorner(page, new PointD(xC, loopReturnY), true, true);
                AddCorner(page, new PointD(xD, loopReturnY), false, true);

                // Optional E-stop Auxiliary Monitor contact.
                if (auxPins != null && auxPins.Length == 2)
                {
                    double xAux = Snap(xD + 16.0, grid);
                    rightMostX = xAux;
                    string posNet = String.IsNullOrWhiteSpace(auxPosNet) ? config.SupplyNet.Trim() : auxPosNet.Trim();
                    string diNet = auxDiNet.Trim();
                    var ipPos = AddInterruptionUp(page, posNet, new PointD(xAux, auxTopY));
                    result.Interruptions.Add(ipPos);
                    if (hasTerms)
                    {
                        string tNum = NextAutoTerminal(usedTerminals, ref autoTermSeq);
                        var term = AddTerminal(page, stripTag, tNum, new PointD(xAux, termY),
                            TerminalKind.FeedThrough, description: description + " 辅助监控");
                        PointD up, down;
                        AlignVerticalTwoPin(term, xAux, termY, null, null, out up, out down);
                        pageTerminals.Add(term);
                        result.Terminals.Add(term);
                    }
                    var aux = AddContactNO(page, deviceTag, new PointD(xAux, fieldContactY),
                        description + " 辅助监控", auxPins);
                    PointD upA, downA;
                    AlignVerticalTwoPin(aux, xAux, fieldContactY, auxPins[0].Trim(), auxPins[1].Trim(), out upA, out downA);
                    result.Functions.Add(aux);
                    var ipDi = AddInterruptionDown(page, diNet, new PointD(xAux, auxExitY));
                    result.Interruptions.Add(ipDi);
                    result.Ports["aux:" + deviceTag] = ipDi.Location;
                    AddWireNumber(page, diNet, new PointD(xAux, Snap(loopReturnY, grid)));
                    cableCrossings.Add(Tuple.Create(xAux, (cableCrossings.Count + 1).ToString(CultureInfo.InvariantCulture)));
                }

                // Optional Door Guard-Lock Solenoid + Feedback Contact.
                if (hasGuardLock)
                {
                    double xLock = Snap(xD + 16.0, grid);
                    rightMostX = xLock;
                    string unlockNet = lockUnlockDoNet.Trim();
                    string commonNet = String.IsNullOrWhiteSpace(lockCommonNet) ? config.ZeroNet.Trim() : lockCommonNet.Trim();
                    var ipDo = AddInterruptionUp(page, unlockNet, new PointD(xLock, auxTopY));
                    result.Interruptions.Add(ipDo);
                    if (hasTerms)
                    {
                        string tNum = NextAutoTerminal(usedTerminals, ref autoTermSeq);
                        var term = AddTerminal(page, stripTag, tNum, new PointD(xLock, termY),
                            TerminalKind.FeedThrough, description: description + " 电磁锁");
                        PointD up, down;
                        AlignVerticalTwoPin(term, xLock, termY, null, null, out up, out down);
                        pageTerminals.Add(term);
                        result.Terminals.Add(term);
                    }
                    var coil = PlaceDevice(page, deviceTag, "IEC_symbol", "Y1", 0,
                        new PointD(xLock, fieldContactY), description + " 锁电磁铁", null, lockCoilPins, main: false);
                    PointD upL, downL;
                    AlignVerticalTwoPin(coil, xLock, fieldContactY, lockCoilPins[0].Trim(), lockCoilPins[1].Trim(), out upL, out downL);
                    result.Functions.Add(coil);
                    var ipCom = AddInterruptionDown(page, commonNet, new PointD(xLock, auxExitY));
                    result.Interruptions.Add(ipCom);
                    result.Ports["lock.coil:" + deviceTag] = ipDo.Location;
                    AddWireNumber(page, unlockNet, new PointD(xLock, Snap((auxTopY + termY) / 2.0, grid)));
                    cableCrossings.Add(Tuple.Create(xLock, (cableCrossings.Count + 1).ToString(CultureInfo.InvariantCulture)));

                    if (lockFbPins != null && lockFbPins.Length == 2)
                    {
                        double xFb = Snap(xLock + 12.0, grid);
                        rightMostX = xFb;
                        string fbNet = lockFbDiNet.Trim();
                        var ipFbSup = AddInterruptionUp(page, config.SupplyNet.Trim(), new PointD(xFb, auxTopY));
                        result.Interruptions.Add(ipFbSup);
                        if (hasTerms)
                        {
                            string tNum = NextAutoTerminal(usedTerminals, ref autoTermSeq);
                            var term = AddTerminal(page, stripTag, tNum, new PointD(xFb, termY),
                                TerminalKind.FeedThrough, description: description + " 锁反馈");
                            PointD up, down;
                            AlignVerticalTwoPin(term, xFb, termY, null, null, out up, out down);
                            pageTerminals.Add(term);
                            result.Terminals.Add(term);
                        }
                        var fb = AddContactNO(page, deviceTag, new PointD(xFb, fieldContactY),
                            description + " 锁状态反馈", lockFbPins);
                        PointD upF, downF;
                        AlignVerticalTwoPin(fb, xFb, fieldContactY, lockFbPins[0].Trim(), lockFbPins[1].Trim(), out upF, out downF);
                        result.Functions.Add(fb);
                        var ipFbDi = AddInterruptionDown(page, fbNet, new PointD(xFb, auxExitY));
                        result.Interruptions.Add(ipFbDi);
                        result.Ports["lock.fb:" + deviceTag] = ipFbDi.Location;
                        AddWireNumber(page, fbNet, new PointD(xFb, Snap(loopReturnY, grid)));
                        cableCrossings.Add(Tuple.Create(xFb, (cableCrossings.Count + 1).ToString(CultureInfo.InvariantCulture)));
                    }
                }

                PlaceCableOverLanes(page, result, config, placedCableTags,
                    cableTag, cableType, cablePartNumber, description, cableY, cableCrossings);

                PlaceBoxedFieldZone(page, config, location,
                    Snap(slotLeft - 2.0, grid), fieldBoxBottom,
                    Snap(rightMostX + 6.0, grid), fieldBoxTop,
                    description);
            }

            private static void DrawLightCurtainOnInputsPage(Page page, CircuitBlockResult result,
                SafetySystemConfig config, HashSet<string> placedCableTags,
                SafetyLightCurtainSpec lc, double slotLeft, double busTopY, double termY, double cableY,
                double fieldBoxTop, double fieldBoxBottom,
                string stripTag, List<Terminal> pageTerminals, HashSet<string> usedTerminals, ref int autoTermSeq)
            {
                double grid = config.GridMm;
                bool hasPe = !String.IsNullOrWhiteSpace(lc.EarthNet);
                string supNet = String.IsNullOrWhiteSpace(lc.SupplyNet) ? config.SupplyNet.Trim() : lc.SupplyNet.Trim();
                string zeroNet = String.IsNullOrWhiteSpace(lc.ZeroNet) ? config.ZeroNet.Trim() : lc.ZeroNet.Trim();
                string earthNet = hasPe ? lc.EarthNet.Trim() : null;
                string desc = String.IsNullOrWhiteSpace(lc.Description) ? "安全光栅" : lc.Description.Trim();

                double lcBoxTop = SnapDown(fieldBoxTop - 16.0, grid);
                double lcBoxBottom = SnapDown(lcBoxTop - 28.0, grid);
                if (lcBoxBottom < fieldBoxBottom + 8.0)
                    lcBoxBottom = SnapUp(fieldBoxBottom + 8.0, grid);

                // Emitter box (left).
                double emLeft = Snap(slotLeft + 4.0, grid);
                double emWidth = hasPe ? 40.0 : 32.0;
                double emRight = Snap(emLeft + emWidth, grid);
                PlaceStyledDeviceBox(page, result, lc.EmitterTag.Trim(), emLeft, lcBoxBottom, emRight, lcBoxTop,
                    desc + " 发射器", lc.EmitterPartNumber, true);

                var cableCrossings = new List<Tuple<double, string>>();
                double emPin1X = Snap(emLeft + 8.0, grid);
                double emPin2X = Snap(emPin1X + 12.0, grid);
                PlaceBoxPin(page, result, lc.EmitterTag.Trim(), lc.EmitterSupplyPins[0].Trim(), new PointD(emPin1X, lcBoxTop), true);
                PlaceBoxPin(page, result, lc.EmitterTag.Trim(), lc.EmitterSupplyPins[1].Trim(), new PointD(emPin2X, lcBoxTop), true);
                PlaceLightCurtainLane(page, result, config.GridMm, stripTag, pageTerminals, usedTerminals, ref autoTermSeq,
                    emPin1X, busTopY, termY, supNet, TerminalKind.FeedThrough, desc + " TX +24V", false);
                PlaceLightCurtainLane(page, result, config.GridMm, stripTag, pageTerminals, usedTerminals, ref autoTermSeq,
                    emPin2X, busTopY, termY, zeroNet, TerminalKind.FeedThrough, desc + " TX 0V", false);
                cableCrossings.Add(Tuple.Create(emPin1X, "1"));
                cableCrossings.Add(Tuple.Create(emPin2X, "2"));
                if (hasPe)
                {
                    double emPeX = Snap(emPin2X + 12.0, grid);
                    PlaceBoxPin(page, result, lc.EmitterTag.Trim(), "PE", new PointD(emPeX, lcBoxTop), true);
                    PlaceLightCurtainLane(page, result, config.GridMm, stripTag, pageTerminals, usedTerminals, ref autoTermSeq,
                        emPeX, busTopY, termY, earthNet, TerminalKind.ProtectiveEarth, desc + " TX PE", false);
                    cableCrossings.Add(Tuple.Create(emPeX, "GNYE"));
                }

                // Receiver box (right) with OSSD1 and OSSD2 independent lanes.
                double rxLeft = Snap(emRight + 12.0, grid);
                double rxWidth = hasPe ? 68.0 : 56.0;
                double rxRight = Snap(rxLeft + rxWidth, grid);
                PlaceStyledDeviceBox(page, result, lc.ReceiverTag.Trim(), rxLeft, lcBoxBottom, rxRight, lcBoxTop,
                    desc + " 接收器", lc.ReceiverPartNumber, true);

                // Dashed optical beam indicator between Emitter and Receiver.
                double midY = Snap((lcBoxBottom + lcBoxTop) / 2.0, grid);
                EplanApiToolkit.DashedLineC(page, new PointD(emRight + 2.0, midY), new PointD(rxLeft - 2.0, midY), 1, 0.18, 2.0, 1.5);

                double rxSup1X = Snap(rxLeft + 8.0, grid);
                double rxSup2X = Snap(rxSup1X + 12.0, grid);
                double rxOssd1X = Snap(rxSup2X + 12.0, grid);
                double rxOssd2X = Snap(rxOssd1X + 12.0, grid);

                PlaceBoxPin(page, result, lc.ReceiverTag.Trim(), lc.ReceiverSupplyPins[0].Trim(), new PointD(rxSup1X, lcBoxTop), true);
                PlaceBoxPin(page, result, lc.ReceiverTag.Trim(), lc.ReceiverSupplyPins[1].Trim(), new PointD(rxSup2X, lcBoxTop), true);
                PlaceBoxPin(page, result, lc.ReceiverTag.Trim(), lc.Ossd1Pin.Trim(), new PointD(rxOssd1X, lcBoxTop), true);
                PlaceBoxPin(page, result, lc.ReceiverTag.Trim(), lc.Ossd2Pin.Trim(), new PointD(rxOssd2X, lcBoxTop), true);

                PlaceLightCurtainLane(page, result, config.GridMm, stripTag, pageTerminals, usedTerminals, ref autoTermSeq,
                    rxSup1X, busTopY, termY, supNet, TerminalKind.FeedThrough, desc + " RX +24V", false);
                PlaceLightCurtainLane(page, result, config.GridMm, stripTag, pageTerminals, usedTerminals, ref autoTermSeq,
                    rxSup2X, busTopY, termY, zeroNet, TerminalKind.FeedThrough, desc + " RX 0V", false);
                PlaceLightCurtainLane(page, result, config.GridMm, stripTag, pageTerminals, usedTerminals, ref autoTermSeq,
                    rxOssd1X, busTopY, termY, lc.Ossd1Net.Trim(), TerminalKind.FeedThrough, desc + " OSSD1", true);
                PlaceLightCurtainLane(page, result, config.GridMm, stripTag, pageTerminals, usedTerminals, ref autoTermSeq,
                    rxOssd2X, busTopY, termY, lc.Ossd2Net.Trim(), TerminalKind.FeedThrough, desc + " OSSD2", true);

                cableCrossings.Add(Tuple.Create(rxSup1X, (cableCrossings.Count + 1).ToString(CultureInfo.InvariantCulture)));
                cableCrossings.Add(Tuple.Create(rxSup2X, (cableCrossings.Count + 1).ToString(CultureInfo.InvariantCulture)));
                cableCrossings.Add(Tuple.Create(rxOssd1X, (cableCrossings.Count + 1).ToString(CultureInfo.InvariantCulture)));
                cableCrossings.Add(Tuple.Create(rxOssd2X, (cableCrossings.Count + 1).ToString(CultureInfo.InvariantCulture)));
                if (hasPe)
                {
                    double rxPeX = Snap(rxOssd2X + 12.0, grid);
                    PlaceBoxPin(page, result, lc.ReceiverTag.Trim(), "PE", new PointD(rxPeX, lcBoxTop), true);
                    PlaceLightCurtainLane(page, result, config.GridMm, stripTag, pageTerminals, usedTerminals, ref autoTermSeq,
                        rxPeX, busTopY, termY, earthNet, TerminalKind.ProtectiveEarth, desc + " RX PE", false);
                    cableCrossings.Add(Tuple.Create(rxPeX, "GNYE"));
                }

                PlaceCableOverLanes(page, result, config, placedCableTags,
                    lc.CableTag, lc.CableType, lc.CablePartNumber, desc, cableY, cableCrossings);

                PlaceBoxedFieldZone(page, config, lc.Location,
                    Snap(emLeft - 4.0, grid), fieldBoxBottom,
                    Snap(rxRight + 4.0, grid), fieldBoxTop,
                    desc);
            }

            private static void PlaceLightCurtainLane(Page page, CircuitBlockResult result, double grid,
                string stripTag, List<Terminal> pageTerminals, HashSet<string> usedTerminals, ref int autoTermSeq,
                double x, double topY, double termY, string netName, TerminalKind kind, string description, bool recordPort)
            {
                string tNum = kind == TerminalKind.ProtectiveEarth
                    ? (usedTerminals.Add("PE") ? "PE" : "PE" + NextAutoTerminal(usedTerminals, ref autoTermSeq))
                    : NextAutoTerminal(usedTerminals, ref autoTermSeq);
                var term = AddTerminal(page, stripTag, tNum, new PointD(x, termY), kind, description: description);
                PointD up, down;
                AlignVerticalTwoPin(term, x, termY, null, null, out up, out down);
                pageTerminals.Add(term);
                result.Terminals.Add(term);

                var ip = AddInterruptionUp(page, netName, new PointD(x, topY));
                result.Interruptions.Add(ip);
                if (recordPort) result.Ports["ossd:" + netName] = ip.Location;
                AddWireNumber(page, netName, new PointD(x, Snap((topY + termY) / 2.0, grid)),
                    kind == TerminalKind.ProtectiveEarth ? "GNYE" : null);
            }

            private static CircuitBlockResult DrawRelayControllerPage(Page page, SafetySystemConfig config,
                ResolvedPlan plan, PlannedPageDetail detail)
            {
                var result = new CircuitBlockResult();
                double grid = plan.Grid;
                double boxBottom = Snap(plan.Bottom + 92.0, grid);
                double boxTop = Snap(boxBottom + 24.0, grid);
                double lowerLeft = Snap(plan.Left + 12.0, grid);
                double lowerRight = Snap(plan.Right - 12.0, grid);

                string ctrlTag = config.ControllerTag.Trim();
                string ctrlDesc = String.IsNullOrWhiteSpace(config.ControllerDescription)
                    ? "安全继电器" : config.ControllerDescription.Trim();
                string[] relayInPins = plan.RelayInputPins ?? ResolveRelayInputPins(config);

                // Collect upper pins for relay: dry-contact chain pins + light curtain OSSD pins + supply pins.
                var upperPins = new List<Tuple<string, string, string>>();
                if (plan.DryChainPageCount > 0)
                {
                    upperPins.Add(Tuple.Create(relayInPins[0], plan.ChainCh1FeedNet, "relay.ch1.send"));
                    upperPins.Add(Tuple.Create(relayInPins[1], plan.ChainCh1ReturnNet, "relay.ch1.recv"));
                    upperPins.Add(Tuple.Create(relayInPins[2], plan.ChainCh2FeedNet, "relay.ch2.send"));
                    upperPins.Add(Tuple.Create(relayInPins[3], plan.ChainCh2ReturnNet, "relay.ch2.recv"));
                }
                for (int i = 0; i < plan.LightCurtains.Length; i++)
                {
                    var lc = plan.LightCurtains[i];
                    string p1 = plan.LightCurtains.Length == 1 ? "OSSD1" : "LC" + (i + 1).ToString(CultureInfo.InvariantCulture) + "_1";
                    string p2 = plan.LightCurtains.Length == 1 ? "OSSD2" : "LC" + (i + 1).ToString(CultureInfo.InvariantCulture) + "_2";
                    upperPins.Add(Tuple.Create(p1, lc.Ossd1Net.Trim(), "relay.ossd1." + i.ToString(CultureInfo.InvariantCulture)));
                    upperPins.Add(Tuple.Create(p2, lc.Ossd2Net.Trim(), "relay.ossd2." + i.ToString(CultureInfo.InvariantCulture)));
                }
                upperPins.Add(Tuple.Create(config.SupplyPins[0].Trim(), config.SupplyNet.Trim(), "controller.supply"));
                upperPins.Add(Tuple.Create(config.SupplyPins[1].Trim(), config.ZeroNet.Trim(), "controller.zero"));

                bool hasFeedbackLoop = !String.IsNullOrWhiteSpace(config.ResetButtonTag) || plan.EdmContacts.Length > 0;

                // Elastic box width sized from actual pin span instead of stretching 336 mm across the sheet.
                double maxBoxW = lowerRight - lowerLeft;
                double pinSpanW = Math.Max(64.0, Math.Max(0, upperPins.Count - 1) * 20.0 + 24.0);
                double feedbackW = hasFeedbackLoop ? 72.0 : 0.0;
                double desiredW = Math.Min(maxBoxW, SnapUp(Math.Max(96.0, pinSpanW + feedbackW), grid));
                double boxLeft = Snap(lowerLeft + (maxBoxW - desiredW) / 2.0, grid);
                if (boxLeft < lowerLeft) boxLeft = lowerLeft;
                double boxRight = Snap(boxLeft + desiredW, grid);
                if (boxRight > lowerRight)
                {
                    boxRight = lowerRight;
                    boxLeft = SnapDown(boxRight - desiredW, grid);
                }

                // Attempt vendor RT=1 macro insertion first (validating that all required input/supply pins resolve).
                var macroInfo = TryInsertSafetyRelayMacro(page, result, config, ctrlTag, ctrlDesc,
                    new PointD(boxLeft, boxTop), boxTop, lowerLeft + 16.0, grid, plan.Left,
                    info =>
                    {
                        if (plan.DryChainPageCount > 0)
                        {
                            PointD c1s, c1r, c2s, c2r;
                            if (!TryResolveMacroInputPins(info, relayInPins, out c1s, out c1r, out c2s, out c2r))
                                return false;
                        }
                        PointD supA1, supA2;
                        if (!TryGetMacroPin(info, config.SupplyPins[0], out supA1) ||
                            !TryGetMacroPin(info, config.SupplyPins[1], out supA2))
                            return false;
                        for (int i = 0; i < plan.LightCurtains.Length; i++)
                        {
                            string p1 = plan.LightCurtains.Length == 1 ? "OSSD1" : "LC" + (i + 1).ToString(CultureInfo.InvariantCulture) + "_1";
                            string p2 = plan.LightCurtains.Length == 1 ? "OSSD2" : "LC" + (i + 1).ToString(CultureInfo.InvariantCulture) + "_2";
                            PointD o1, o2;
                            if (!TryGetMacroPin(info, p1, out o1) || !TryGetMacroPin(info, p2, out o2))
                                return false;
                        }
                        return true;
                    });

                if (macroInfo != null)
                {
                    double macroTopY = macroInfo.BodyTop > macroInfo.BodyBottom ? Snap(macroInfo.BodyTop, grid) : boxTop;
                    double macroBottomY = macroInfo.BodyTop > macroInfo.BodyBottom ? Snap(macroInfo.BodyBottom, grid) : boxBottom;
                    double ipY = Snap(macroTopY + 32.0, grid);
                    double downIpY = Snap(macroBottomY - 24.0, grid);

                    PointD c1s = new PointD(0, 0), c1r = new PointD(0, 0), c2s = new PointD(0, 0), c2r = new PointD(0, 0);
                    if (plan.DryChainPageCount > 0)
                        TryResolveMacroInputPins(macroInfo, relayInPins, out c1s, out c1r, out c2s, out c2r);

                    var usedUpXs = new HashSet<double>();
                    for (int i = 0; i < upperPins.Count; i++)
                    {
                        PointD pt;
                        if (plan.DryChainPageCount > 0 && i == 0) pt = c1s;
                        else if (plan.DryChainPageCount > 0 && i == 1) pt = c1r;
                        else if (plan.DryChainPageCount > 0 && i == 2) pt = c2s;
                        else if (plan.DryChainPageCount > 0 && i == 3) pt = c2r;
                        else TryGetMacroPin(macroInfo, upperPins[i].Item1, out pt);

                        bool facesDown = Math.Abs(pt.Y - macroBottomY) < Math.Abs(macroTopY - pt.Y) &&
                            macroTopY - macroBottomY > 8.0;
                        double x = Snap(pt.X, grid);
                        if (facesDown)
                        {
                            var ip = AddInterruptionDown(page, upperPins[i].Item2, new PointD(x, downIpY));
                            result.Interruptions.Add(ip);
                            result.Ports[upperPins[i].Item3] = ip.Location;
                            AddWireNumber(page, upperPins[i].Item2, new PointD(x, Snap((pt.Y + downIpY) / 2.0, grid)));
                        }
                        else
                        {
                            double laneX = x;
                            while (!usedUpXs.Add(Math.Round(laneX, 2))) laneX = Snap(laneX + grid, grid);
                            if (Math.Abs(laneX - x) > Tolerance)
                                ConnectPinToLane(page, x, laneX, Snap(macroTopY + 8.0, grid));
                            var ip = AddInterruptionUp(page, upperPins[i].Item2, new PointD(laneX, ipY));
                            result.Interruptions.Add(ip);
                            result.Ports[upperPins[i].Item3] = ip.Location;
                            AddWireNumber(page, upperPins[i].Item2, new PointD(laneX, Snap((macroTopY + ipY) / 2.0, grid)));
                        }
                    }

                    if (hasFeedbackLoop)
                    {
                        double feedX = Snap(macroInfo.BodyRight - 48.0, grid);
                        double retX = Snap(macroInfo.BodyRight - 8.0, grid);
                        double pinY = macroBottomY;
                        ResolveMacroResetPins(macroInfo, config, feedX, retX, macroBottomY, out feedX, out retX, out pinY);
                        bool loopAtTop = Math.Abs(pinY - macroTopY) <= Math.Abs(pinY - macroBottomY);
                        if (loopAtTop)
                        {
                            DrawEdmResetLoopOnRelay(page, result, config, plan, ctrlTag, feedX, retX, pinY, false);
                        }
                        else
                        {
                            double edmBottomY = SnapUp(Math.Max(plan.Bottom + 44.0, pinY - 36.0), grid);
                            AddCorner(page, new PointD(feedX, edmBottomY), true, true);
                            AddCorner(page, new PointD(retX, edmBottomY), false, true);
                            var loopItems = new List<Tuple<bool, string, string, string[], string>>();
                            if (!String.IsNullOrWhiteSpace(config.ResetButtonTag))
                                loopItems.Add(Tuple.Create(true, config.ResetButtonTag.Trim(), "安全手动复位",
                                    config.ResetButtonPins, config.ResetButtonPart));
                            for (int i = 0; i < plan.EdmContacts.Length; i++)
                            {
                                var edm = plan.EdmContacts[i];
                                loopItems.Add(Tuple.Create(false, edm.ContactorTag.Trim(),
                                    String.IsNullOrWhiteSpace(edm.Description) ? "EDM 强制导向反馈" : edm.Description.Trim(),
                                    edm.Pins, (string)null));
                            }
                            for (int i = 0; i < loopItems.Count; i++)
                            {
                                double cy = Snap(pinY - 12.0 - (i / 2) * 12.0, grid);
                                if (cy <= edmBottomY + 4.0) break;
                                double cx = (i % 2 == 0) ? retX : feedX;
                                PlaceEdmOrResetContact(page, result, loopItems[i].Item1, loopItems[i].Item2,
                                    loopItems[i].Item3, loopItems[i].Item4, loopItems[i].Item5, cx, cy, (retX - feedX) < 28.0);
                            }
                        }
                    }

                    DrawRelayLowerOutputsAndWarning(page, result, config, plan, detail.OutputZones,
                        lowerLeft, Math.Min(boxBottom, macroBottomY), lowerRight);
                    return result;
                }

                PlaceStyledDeviceBox(page, result, ctrlTag, boxLeft, boxBottom, boxRight, boxTop,
                    ctrlDesc, config.ControllerPartNumber, true);

                double feedbackReserve = hasFeedbackLoop ? 72.0 : 8.0;
                double upperAreaRight = SnapDown(boxRight - feedbackReserve, grid);
                double[] pinXs = AutoColumns(boxLeft + 8.0, upperAreaRight, upperPins.Count, grid, 16.0, 28.0, 4.0);
                double stdIpY = Snap(boxTop + 32.0, grid);

                for (int i = 0; i < upperPins.Count; i++)
                {
                    double x = pinXs[i];
                    PlaceBoxPin(page, result, ctrlTag, upperPins[i].Item1, new PointD(x, boxTop), true);
                    var ip = AddInterruptionUp(page, upperPins[i].Item2, new PointD(x, stdIpY));
                    result.Interruptions.Add(ip);
                    result.Ports[upperPins[i].Item3] = ip.Location;
                    AddWireNumber(page, upperPins[i].Item2, new PointD(x, Snap(boxTop + 16.0, grid)));
                }

                if (hasFeedbackLoop)
                {
                    double loopFeedX = Snap(upperAreaRight + 12.0, grid);
                    double loopRetX = Snap(Math.Min(boxRight - 12.0, loopFeedX + 44.0), grid);
                    DrawEdmResetLoopOnRelay(page, result, config, plan, ctrlTag, loopFeedX, loopRetX, boxTop);
                }

                DrawRelayLowerOutputsAndWarning(page, result, config, plan, detail.OutputZones,
                    lowerLeft, boxBottom, lowerRight);
                return result;
            }

            private static void DrawEdmResetLoopOnRelay(Page page, CircuitBlockResult result,
                SafetySystemConfig config, ResolvedPlan plan, string ctrlTag,
                double loopFeedX, double loopRetX, double boxTop, bool placePins = true)
            {
                double grid = plan.Grid;
                if (placePins)
                {
                    PlaceBoxPin(page, result, ctrlTag, config.ResetLoopPins[0].Trim(), new PointD(loopFeedX, boxTop), true);
                    PlaceBoxPin(page, result, ctrlTag, config.ResetLoopPins[1].Trim(), new PointD(loopRetX, boxTop), true);
                }

                var loopItems = new List<Tuple<bool, string, string, string[], string>>();
                if (!String.IsNullOrWhiteSpace(config.ResetButtonTag))
                {
                    loopItems.Add(Tuple.Create(true, config.ResetButtonTag.Trim(), "安全手动复位",
                        config.ResetButtonPins, config.ResetButtonPart));
                }
                for (int i = 0; i < plan.EdmContacts.Length; i++)
                {
                    var edm = plan.EdmContacts[i];
                    string edmDesc = String.IsNullOrWhiteSpace(edm.Description) ? "EDM 强制导向反馈" : edm.Description.Trim();
                    loopItems.Add(Tuple.Create(false, edm.ContactorTag.Trim(), edmDesc, edm.Pins, (string)null));
                }

                double stepY = SnapUp(16.0, grid);
                int maxPerLeg = Math.Max(1, (int)Math.Floor((plan.Top - boxTop - 20.0) / stepY));
                if (loopItems.Count > 2 * maxPerLeg)
                {
                    stepY = SnapUp(12.0, grid);
                    maxPerLeg = Math.Max(1, (int)Math.Floor((plan.Top - boxTop - 20.0) / stepY));
                }
                if (loopItems.Count > 2 * maxPerLeg)
                    throw new ArgumentException("Too many EDM/Reset contacts to fit above the safety controller without overlap.");
                int rightCount = Math.Min(loopItems.Count, maxPerLeg);
                int leftCount = loopItems.Count - rightCount;
                int tallestLeg = Math.Max(rightCount, leftCount);
                double loopTopY = Snap(Math.Min(plan.Top - 8.0, boxTop + 16.0 + tallestLeg * stepY), grid);

                AddCorner(page, new PointD(loopFeedX, loopTopY), true, false);
                AddCorner(page, new PointD(loopRetX, loopTopY), false, false);

                for (int i = 0; i < rightCount; i++)
                {
                    var item = loopItems[i];
                    double cy = Snap(loopTopY - 8.0 - i * stepY, grid);
                    PlaceEdmOrResetContact(page, result, item.Item1, item.Item2, item.Item3, item.Item4, item.Item5, loopRetX, cy);
                }
                for (int i = 0; i < leftCount; i++)
                {
                    var item = loopItems[rightCount + i];
                    double cy = Snap(loopTopY - 8.0 - i * stepY, grid);
                    PlaceEdmOrResetContact(page, result, item.Item1, item.Item2, item.Item3, item.Item4, item.Item5, loopFeedX, cy);
                }
            }

            private static void PlaceEdmOrResetContact(Page page, CircuitBlockResult result,
                bool isReset, string tag, string description, string[] pins, string partNumber,
                double x, double upperPinY, bool labelsOnRight = false)
            {
                Function f = isReset
                    ? AddPushButton(page, tag, new PointD(x, upperPinY), false, description, partNumber, pins)
                    : AddContactNC(page, tag, new PointD(x, upperPinY), description, pins);
                PointD up, down;
                AlignVerticalTwoPin(f, x, upperPinY, pins[0].Trim(), pins[1].Trim(), out up, out down);
                if (isReset)
                {
                    if (String.IsNullOrWhiteSpace(partNumber))
                        MarkPending(f, description, new PointD(3, -5));
                    if (labelsOnRight)
                        ArrangeRightLabels(f, 4.5, 4.5, 2.8, 1.4, !String.IsNullOrWhiteSpace(partNumber));
                    else
                        ArrangeLeftLabels(f, -12.0, 4.5, 2.8, 1.4);
                }
                else
                {
                    // Keep EDM contact tag & description well above EPLAN's automatic contact cross-reference (e.g. /50.6:B).
                    if (labelsOnRight)
                        ArrangeRightLabels(f, 4.5, 5.6, 2.6, 1.4, false);
                    else
                        ArrangeLeftLabels(f, -7.5, 5.6, 2.6, 1.4);
                }
                result.Functions.Add(f);
            }

            private static void DrawRelayLowerOutputsAndWarning(Page page, CircuitBlockResult result,
                SafetySystemConfig config, ResolvedPlan plan, List<SafetyOutputZoneSpec> zones,
                double boxLeft, double boxBottom, double boxRight)
            {
                double grid = plan.Grid;
                double warnWidth = 84.0;
                double warnLeft = SnapDown(boxRight - warnWidth, grid);
                double warnBottom = SnapUp(plan.Bottom + 8.0, grid);
                double warnTop = Snap(Math.Min(boxBottom - 16.0, warnBottom + 36.0), grid);

                bool hasAux = !String.IsNullOrWhiteSpace(config.AuxMonitorNet) &&
                              config.AuxMonitorPins != null && config.AuxMonitorPins.Length == 2;
                double auxReserve = hasAux ? 28.0 : 0.0;
                double zonesRight = SnapDown(warnLeft - 12.0 - auxReserve, grid);

                if (zones != null && zones.Count > 0)
                {
                    double zoneSpan = zonesRight - boxLeft;
                    double perZone = Math.Floor(zoneSpan / zones.Count / grid) * grid;
                    for (int i = 0; i < zones.Count; i++)
                    {
                        double zLeft = Snap(boxLeft + i * perZone + 8.0, grid);
                        DrawOutputZone(page, result, config, zones[i], zLeft, plan.Bottom + 12.0, boxBottom - 16.0, zones.Count == 1);
                    }
                }

                if (hasAux)
                {
                    double auxX = Snap(zonesRight + 12.0, grid);
                    string feedNet = config.SupplyNet.Trim();
                    string auxNet = config.AuxMonitorNet.Trim();
                    double feedY = SnapDown(boxBottom - 12.0, grid);
                    double contactY = Snap(boxBottom - 36.0, grid);
                    double exitY = SnapUp(plan.Bottom + 12.0, grid);

                    var ipFeed = AddInterruptionUp(page, feedNet, new PointD(auxX, feedY));
                    var contact = AddContactNO(page, config.ControllerTag.Trim(), new PointD(auxX, contactY),
                        "安全继电器辅助监控", config.AuxMonitorPins);
                    PointD up, down;
                    AlignVerticalTwoPin(contact, auxX, contactY, config.AuxMonitorPins[0].Trim(), config.AuxMonitorPins[1].Trim(), out up, out down);
                    ArrangeLeftLabels(contact, -6, 3, 2.8, 1.4);
                    var ipAux = AddInterruptionDown(page, auxNet, new PointD(auxX, exitY));
                    AddWireNumber(page, auxNet, new PointD(auxX, Snap((down.Y + exitY) / 2.0, grid)));

                    result.Functions.Add(contact);
                    result.Interruptions.Add(ipFeed);
                    result.Interruptions.Add(ipAux);
                    result.Ports["aux.monitor"] = ipAux.Location;
                }

                PlaceSafetyWarningBox(page, config, warnLeft, warnBottom, boxRight, warnTop);
            }

            private static CircuitBlockResult DrawPlcControllerPage(Page page, SafetySystemConfig config,
                ResolvedPlan plan, PlannedPageDetail detail)
            {
                var result = new CircuitBlockResult();
                double grid = plan.Grid;
                double boxBottom = Snap(plan.Bottom + 92.0, grid);
                double boxTop = Snap(boxBottom + 36.0, grid);
                double boxLeft = Snap(plan.Left + 12.0, grid);
                double boxRight = Snap(plan.Right - 12.0, grid);

                string plcTag = config.ControllerTag.Trim();

                // Collect upper pins: Power (on primary page) + F-DI channels (with optional unique TestPulse pins).
                var upperEntries = new List<Tuple<string, string, string, short, short, string, string>>();
                var placedTpKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (detail.IsPrimaryControllerPage)
                {
                    upperEntries.Add(Tuple.Create("", config.SupplyPins[0].Trim(), "", (short)2, (short)5, config.SupplyNet.Trim(), "24V 供电"));
                    upperEntries.Add(Tuple.Create("", config.SupplyPins[1].Trim(), "", (short)2, (short)6, config.ZeroNet.Trim(), "0V 供电"));
                }

                bool hasExternalDry = plan.DryChainPageCount > 0;
                for (int i = 0; i < detail.PlcInputs.Count; i++)
                {
                    var ch = detail.PlcInputs[i];
                    string plug = TrimOrEmpty(ch.Plug);
                    string desc = String.IsNullOrWhiteSpace(ch.Description) ? ch.ChannelName.Trim() : ch.Description.Trim();
                    string tp1 = TrimOrEmpty(ch.TestPulsePin1);
                    string tp2 = TrimOrEmpty(ch.TestPulsePin2);

                    if (tp1.Length > 0 && placedTpKeys.Add(plug + "|" + tp1))
                    {
                        string tp1Net = (i == 0 && detail.IsPrimaryControllerPage && hasExternalDry)
                            ? plan.ChainCh1FeedNet : ch.NetCh1.Trim() + "_T1";
                        upperEntries.Add(Tuple.Create(plug, tp1, "", (short)2, (short)5, tp1Net, desc + " T1"));
                    }
                    upperEntries.Add(Tuple.Create(plug, ch.PinCh1.Trim(), TrimOrEmpty(ch.AddressCh1),
                        (short)1, (short)2, ch.NetCh1.Trim(), desc + " CH1"));

                    if (tp2.Length > 0 && placedTpKeys.Add(plug + "|" + tp2))
                    {
                        string tp2Net = (i == 0 && detail.IsPrimaryControllerPage && hasExternalDry)
                            ? plan.ChainCh2FeedNet : ch.NetCh2.Trim() + "_T2";
                        upperEntries.Add(Tuple.Create(plug, tp2, "", (short)2, (short)5, tp2Net, desc + " T2"));
                    }
                    upperEntries.Add(Tuple.Create(plug, ch.PinCh2.Trim(), TrimOrEmpty(ch.AddressCh2),
                        (short)1, (short)2, ch.NetCh2.Trim(), desc + " CH2"));
                }

                // Collect lower pins: F-DO dual-channel outputs.
                var lowerEntries = new List<Tuple<string, string, string, string, string, bool>>();
                for (int i = 0; i < detail.PlcOutputs.Count; i++)
                {
                    var ch = detail.PlcOutputs[i];
                    string plug = TrimOrEmpty(ch.Plug);
                    string desc = String.IsNullOrWhiteSpace(ch.Description) ? ch.ChannelName.Trim() : ch.Description.Trim();
                    var matchedZone = detail.OutputZones.FirstOrDefault(z => ZoneMatchesPlcOutput(z, ch));
                    bool isStar = matchedZone != null && matchedZone.TargetCount >= 2;
                    lowerEntries.Add(Tuple.Create(plug, ch.PinCh1.Trim(), TrimOrEmpty(ch.AddressCh1), ch.NetCh1.Trim(), desc + " CH1", isStar));
                    lowerEntries.Add(Tuple.Create(plug, ch.PinCh2.Trim(), TrimOrEmpty(ch.AddressCh2), ch.NetCh2.Trim(), desc + " CH2", isStar));
                }

                // Reserve right side if EDM/Reset monitor or inline non-matched OutputZones exist on primary page.
                bool drawEdmBranch = detail.IsPrimaryControllerPage &&
                    (!String.IsNullOrWhiteSpace(config.ResetButtonTag) || plan.EdmContacts.Length > 0);
                var inlineZones = detail.OutputZones
                    .Where(z => !detail.PlcOutputs.Any(ch => ZoneMatchesPlcOutput(z, ch)))
                    .ToList();
                double rightReserve = drawEdmBranch ? 56.0 : 0.0;
                if (inlineZones.Count > 0) rightReserve = Math.Max(rightReserve, 68.0);
                double maxPlcRight = SnapDown(boxRight - rightReserve, grid);
                if (maxPlcRight - boxLeft < 120.0) maxPlcRight = boxRight;

                // Elastic PLCC width sized from actual upper/lower pin count instead of stretching 336 mm.
                int maxSidePins = Math.Max(1, Math.Max(upperEntries.Count, lowerEntries.Count));
                double desiredPlcW = SnapUp(Math.Max(96.0, Math.Max(0, maxSidePins - 1) * 20.0 + 32.0), grid);
                double plcLeft = boxLeft;
                double plcRight = Math.Min(maxPlcRight, Snap(plcLeft + desiredPlcW, grid));
                if (plcRight - plcLeft < 96.0) plcRight = Math.Min(boxRight, Snap(plcLeft + 96.0, grid));

                // Attempt vendor RT=1 macro on primary F-PLC controller page when configured/available.
                InsertedSafetyMacroInfo plcMacro = null;
                if (detail.IsPrimaryControllerPage)
                {
                    string plcDesc = String.IsNullOrWhiteSpace(config.ControllerDescription)
                        ? "安全 PLC 模块" : config.ControllerDescription.Trim();
                    plcMacro = TryInsertSafetyRelayMacro(page, result, config, plcTag, plcDesc,
                        new PointD(plcLeft, boxTop), boxTop, plcLeft + 16.0, grid, plan.Left,
                        info =>
                        {
                            for (int i = 0; i < upperEntries.Count; i++)
                            {
                                PointD pt;
                                string fullKey = String.IsNullOrEmpty(upperEntries[i].Item1)
                                    ? upperEntries[i].Item2 : (upperEntries[i].Item1 + ":" + upperEntries[i].Item2);
                                if (!TryGetMacroPin(info, fullKey, out pt) && !TryGetMacroPin(info, upperEntries[i].Item2, out pt))
                                    return false;
                            }
                            for (int i = 0; i < lowerEntries.Count; i++)
                            {
                                PointD pt;
                                string fullKey = String.IsNullOrEmpty(lowerEntries[i].Item1)
                                    ? lowerEntries[i].Item2 : (lowerEntries[i].Item1 + ":" + lowerEntries[i].Item2);
                                if (!TryGetMacroPin(info, fullKey, out pt) && !TryGetMacroPin(info, lowerEntries[i].Item2, out pt))
                                    return false;
                            }
                            return true;
                        });
                }

                if (plcMacro != null)
                {
                    double mTop = plcMacro.BodyTop > plcMacro.BodyBottom ? Snap(plcMacro.BodyTop, grid) : boxTop;
                    double mBottom = plcMacro.BodyTop > plcMacro.BodyBottom ? Snap(plcMacro.BodyBottom, grid) : boxBottom;
                    if (plcMacro.BodyRight > plcMacro.BodyLeft)
                        plcRight = Math.Max(plcRight, SnapUp(plcMacro.BodyRight, grid));
                    double upperIpY = Snap(mTop + 32.0, grid);
                    double lowerIpY = Snap(mBottom - 36.0, grid);
                    for (int i = 0; i < upperEntries.Count; i++)
                    {
                        var e = upperEntries[i];
                        PointD pt;
                        string fullKey = String.IsNullOrEmpty(e.Item1) ? e.Item2 : (e.Item1 + ":" + e.Item2);
                        if (!TryGetMacroPin(plcMacro, fullKey, out pt)) TryGetMacroPin(plcMacro, e.Item2, out pt);
                        double x = Snap(pt.X, grid);
                        var ip = AddInterruptionUp(page, e.Item6, new PointD(x, upperIpY));
                        result.Interruptions.Add(ip);
                        result.Ports["fplc.in." + e.Item2] = ip.Location;
                        AddWireNumber(page, e.Item6, new PointD(x, Snap((mTop + upperIpY) / 2.0, grid)));
                    }
                    for (int i = 0; i < lowerEntries.Count; i++)
                    {
                        var e = lowerEntries[i];
                        PointD pt;
                        string fullKey = String.IsNullOrEmpty(e.Item1) ? e.Item2 : (e.Item1 + ":" + e.Item2);
                        if (!TryGetMacroPin(plcMacro, fullKey, out pt)) TryGetMacroPin(plcMacro, e.Item2, out pt);
                        double x = Snap(pt.X, grid);
                        var ip = AddInterruptionDown(page, e.Item4, new PointD(x, lowerIpY), e.Item6);
                        result.Interruptions.Add(ip);
                        result.Ports["fplc.out." + e.Item2] = ip.Location;
                        AddWireNumber(page, e.Item4, new PointD(x, Snap((mBottom + lowerIpY) / 2.0, grid)));
                    }
                    boxTop = mTop;
                    boxBottom = mBottom;
                }
                else
                {
                    PlacePlcBox(page, result, config, plcLeft, boxBottom, plcRight, boxTop, detail.IsPrimaryControllerPage);

                    if (upperEntries.Count > 0)
                    {
                        double minPitch = upperEntries.Count > 10 ? 12.0 : 16.0;
                        double[] upperXs = AutoColumns(plcLeft + 8.0, plcRight - 8.0, upperEntries.Count, grid, minPitch, 28.0, 4.0);
                        double upperIpY = Snap(boxTop + 32.0, grid);
                        for (int i = 0; i < upperEntries.Count; i++)
                        {
                            var e = upperEntries[i];
                            double x = upperXs[i];
                            PlacePlcPin(page, result, plcTag, new PointD(x, boxTop), true,
                                e.Item1, e.Item2, e.Item4, e.Item5, e.Item3,
                                e.Item4 == 1 ? "BOOL" : null, e.Item7);
                            var ip = AddInterruptionUp(page, e.Item6, new PointD(x, upperIpY));
                            result.Interruptions.Add(ip);
                            result.Ports["fplc.in." + e.Item2] = ip.Location;
                            AddWireNumber(page, e.Item6, new PointD(x, Snap(boxTop + 16.0, grid)));
                        }
                    }

                    if (lowerEntries.Count > 0)
                    {
                        double warnWidth = 84.0;
                        double lowerRight = SnapDown(Math.Min(plcRight - 8.0, boxRight - warnWidth - 12.0), grid);
                        if (lowerRight - (plcLeft + 8.0) < lowerEntries.Count * 16.0)
                            lowerRight = plcRight - 8.0;
                        double[] lowerXs = AutoColumns(plcLeft + 8.0, lowerRight, lowerEntries.Count, grid, 16.0, 28.0, 4.0);
                        double lowerIpY = Snap(boxBottom - 36.0, grid);
                        for (int i = 0; i < lowerEntries.Count; i++)
                        {
                            var e = lowerEntries[i];
                            double x = lowerXs[i];
                            PlacePlcPin(page, result, plcTag, new PointD(x, boxBottom), false,
                                e.Item1, e.Item2, 1, 3, e.Item3, "BOOL", e.Item5);
                            var ip = AddInterruptionDown(page, e.Item4, new PointD(x, lowerIpY), e.Item6);
                            result.Interruptions.Add(ip);
                            result.Ports["fplc.out." + e.Item2] = ip.Location;
                            AddWireNumber(page, e.Item4, new PointD(x, Snap(boxBottom - 18.0, grid)));
                        }
                    }
                }

                // Draw EDM / Reset monitoring branch on the right side of the upper zone when configured.
                if (drawEdmBranch && plcRight < boxRight - 24.0)
                {
                    double edmX = Snap(Math.Min(boxRight - 16.0, plcRight + 24.0), grid);
                    var items = new List<Tuple<bool, string, string, string[], string>>();
                    if (!String.IsNullOrWhiteSpace(config.ResetButtonTag))
                        items.Add(Tuple.Create(true, config.ResetButtonTag.Trim(), "安全手动复位",
                            config.ResetButtonPins, config.ResetButtonPart));
                    foreach (var edm in plan.EdmContacts)
                        items.Add(Tuple.Create(false, edm.ContactorTag.Trim(),
                            String.IsNullOrWhiteSpace(edm.Description) ? "EDM 反馈" : edm.Description.Trim(),
                            edm.Pins, (string)null));

                    double topFeedY = SnapDown(plan.Top - 12.0, grid);
                    var ipFeed = AddInterruptionUp(page, config.SupplyNet.Trim(), new PointD(edmX, topFeedY));
                    result.Interruptions.Add(ipFeed);
                    double stepY = SnapUp(16.0, grid);
                    double lastY = topFeedY;
                    for (int i = 0; i < items.Count; i++)
                    {
                        double cy = Snap(topFeedY - 12.0 - i * stepY, grid);
                        if (cy < boxTop + 12.0) break;
                        PlaceEdmOrResetContact(page, result, items[i].Item1, items[i].Item2, items[i].Item3,
                            items[i].Item4, items[i].Item5, edmX, cy);
                        lastY = cy - 8.0;
                    }
                    string edmOutNet = !String.IsNullOrWhiteSpace(config.AuxMonitorNet)
                        ? config.AuxMonitorNet.Trim()
                        : (String.IsNullOrWhiteSpace(plan.EdmFallbackNet) ? "SAFETY_EDM_FB" : plan.EdmFallbackNet);
                    var ipOut = AddInterruptionDown(page, edmOutNet, new PointD(edmX, Snap(Math.Max(boxTop, lastY - 12.0), grid)));
                    result.Interruptions.Add(ipOut);
                    result.Ports["fplc.edm"] = ipOut.Location;
                }

                for (int i = 0; i < inlineZones.Count; i++)
                {
                    double zLeft = Snap(plcRight + 12.0, grid);
                    DrawOutputZone(page, result, config, inlineZones[i], zLeft, plan.Bottom + 12.0, boxBottom - 12.0);
                }

                double wLeft = SnapDown(boxRight - 80.0, grid);
                double wBottom = SnapUp(plan.Bottom + 8.0, grid);
                PlaceSafetyWarningBox(page, config, wLeft, wBottom, boxRight, Snap(wBottom + 32.0, grid));
                return result;
            }

            private static CircuitBlockResult DrawOutputExpansionPage(Page page, SafetySystemConfig config,
                ResolvedPlan plan, PlannedPageDetail detail)
            {
                var result = new CircuitBlockResult();
                double grid = plan.Grid;
                var zones = detail.OutputZones;
                double usableLeft = SnapUp(plan.Left + 16.0, grid);
                double usableRight = SnapDown(plan.Right - 16.0, grid);
                double zoneTop = SnapDown(plan.Top - 20.0, grid);
                double zoneBottom = SnapUp(plan.Bottom + 48.0, grid);

                if (zones.Count > 0)
                {
                    double perZone = Math.Floor((usableRight - usableLeft) / zones.Count / grid) * grid;
                    for (int i = 0; i < zones.Count; i++)
                    {
                        double zLeft = Snap(usableLeft + i * perZone + 8.0, grid);
                        DrawOutputZone(page, result, config, zones[i], zLeft, zoneBottom, zoneTop);
                    }
                }

                double wLeft = SnapDown(usableRight - 96.0, grid);
                double wBottom = SnapUp(plan.Bottom + 8.0, grid);
                PlaceSafetyWarningBox(page, config, wLeft, wBottom, usableRight, Snap(wBottom + 32.0, grid));
                return result;
            }

            private static void DrawOutputZone(Page page, CircuitBlockResult result,
                SafetySystemConfig config, SafetyOutputZoneSpec zone,
                double zoneLeftX, double bottomY, double topY, bool wideLayout = false)
            {
                double grid = config.GridMm;
                string feed1 = String.IsNullOrWhiteSpace(zone.OutputFeed1Net) ? config.SupplyNet.Trim() : zone.OutputFeed1Net.Trim();
                string feed2 = String.IsNullOrWhiteSpace(zone.OutputFeed2Net) ? config.SupplyNet.Trim() : zone.OutputFeed2Net.Trim();
                string sto1 = zone.Sto1Net.Trim();
                string sto2 = zone.Sto2Net.Trim();
                bool isStar = zone.TargetCount >= 2;

                string caption = zone.ZoneName.Trim();
                if (zone.TargetDescriptions != null && zone.TargetDescriptions.Length > 0)
                {
                    var nonEmpty = zone.TargetDescriptions.Where(t => !String.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToArray();
                    if (nonEmpty.Length > 0)
                        caption = caption + " (" + String.Join(" / ", nonEmpty) + ")";
                }
                AddZoneLabel(page, caption, new PointD(zoneLeftX, Snap(topY + 11.0, grid)), 1.6);

                double laneStep = SnapUp(wideLayout ? 48.0 : 32.0, grid);
                bool hasContactors = ZoneHasContactors(zone);
                if (!hasContactors)
                {
                    double x1 = Snap(zoneLeftX + (wideLayout ? 24.0 : 12.0), grid);
                    double x2 = Snap(x1 + laneStep, grid);
                    double contactY = Snap((topY + bottomY) / 2.0 + 4.0, grid);

                    DrawSingleStoContactLane(page, result, grid, config.ControllerTag.Trim(),
                        zone.Channel1OutputPins, feed1, sto1, isStar,
                        "安全输出 CH1", x1, topY, contactY, bottomY);
                    DrawSingleStoContactLane(page, result, grid, config.ControllerTag.Trim(),
                        zone.Channel2OutputPins, feed2, sto2, isStar,
                        "安全输出 CH2", x2, topY, contactY, bottomY);
                }
                else
                {
                    string k1Tag = zone.Contactor1Tag.Trim();
                    string k2Tag = zone.Contactor2Tag.Trim();
                    string coilRet = String.IsNullOrWhiteSpace(zone.CoilReturnNet) ? config.ZeroNet.Trim() : zone.CoilReturnNet.Trim();
                    bool placeRelayContact = config.ControllerKind == SafetyControllerKind.SafetyRelay &&
                        String.Equals(feed1, feed2, StringComparison.OrdinalIgnoreCase);
                    double kStep = SnapUp(20.0, grid);
                    double xK1Coil = Snap(zoneLeftX + 8.0, grid);
                    double xK2Coil = Snap(xK1Coil + kStep, grid);
                    double xK1Out = Snap(xK2Coil + kStep + 4.0, grid);
                    double xK2Out = Snap(xK1Out + kStep, grid);

                    double coilY = Snap(bottomY + 24.0, grid);
                    double ctrlContactY = Snap(Math.Min(topY - 16.0, coilY + 28.0), grid);

                    // Lane 1 & 2: Redundant safety contactor coils K1 & K2 with parameterized coil pins.
                    string[] k1CoilPins = (zone.Contactor1CoilPins != null && zone.Contactor1CoilPins.Length == 2)
                        ? zone.Contactor1CoilPins : new[] { "A1", "A2" };
                    string[] k2CoilPins = (zone.Contactor2CoilPins != null && zone.Contactor2CoilPins.Length == 2)
                        ? zone.Contactor2CoilPins : new[] { "A1", "A2" };
                    DrawContactorCoilLane(page, result, config, zone, placeRelayContact, k1Tag, zone.Contactor1Part,
                        zone.Channel1OutputPins, k1CoilPins, feed1, coilRet, xK1Coil, topY, ctrlContactY, coilY, bottomY, "CH1");
                    DrawContactorCoilLane(page, result, config, zone, placeRelayContact, k2Tag, zone.Contactor2Part,
                        zone.Channel2OutputPins, k2CoilPins, feed2, coilRet, xK2Coil, topY, ctrlContactY, coilY, bottomY, "CH2");

                    // Lane 3 & 4: Redundant NO contacts of separate contactors K1 & K2 feeding STO1 & STO2.
                    // K2 is a separate physical contactor (Contactor2Tag != Contactor1Tag), so its default primary NO contact is 13/14 (not forced to 23/24).
                    string[] k1Pins = (zone.Contactor1ContactPins != null && zone.Contactor1ContactPins.Length == 2)
                        ? zone.Contactor1ContactPins
                        : (placeRelayContact ? new[] { "13", "14" } : zone.Channel1OutputPins);
                    string[] k2Pins = (zone.Contactor2ContactPins != null && zone.Contactor2ContactPins.Length == 2)
                        ? zone.Contactor2ContactPins
                        : (placeRelayContact ? new[] { "13", "14" } : zone.Channel2OutputPins);
                    double outContactY = Snap((topY + bottomY) / 2.0 + 4.0, grid);
                    DrawSingleStoContactLane(page, result, grid, k1Tag, k1Pins, config.SupplyNet.Trim(), sto1, isStar,
                        zone.ZoneName.Trim() + " STO CH1", xK1Out, topY, outContactY, bottomY);
                    DrawSingleStoContactLane(page, result, grid, k2Tag, k2Pins, config.SupplyNet.Trim(), sto2, isStar,
                        zone.ZoneName.Trim() + " STO CH2", xK2Out, topY, outContactY, bottomY);
                }
            }

            private static void DrawContactorCoilLane(Page page, CircuitBlockResult result,
                SafetySystemConfig config, SafetyOutputZoneSpec zone, bool placeRelayContact,
                string contactorTag, string contactorPart, string[] ctrlPins, string[] coilPins,
                string feedNet, string coilReturnNet,
                double x, double topY, double ctrlContactY, double coilY, double bottomY, string chLabel)
            {
                var ipFeed = AddInterruptionUp(page, feedNet, new PointD(x, topY));
                result.Interruptions.Add(ipFeed);

                if (placeRelayContact)
                {
                    var ctrlNo = AddContactNO(page, config.ControllerTag.Trim(), new PointD(x, ctrlContactY),
                        zone.ZoneName.Trim() + " 驱动 " + chLabel, ctrlPins);
                    PointD upC, downC;
                    AlignVerticalTwoPin(ctrlNo, x, ctrlContactY, ctrlPins[0].Trim(), ctrlPins[1].Trim(), out upC, out downC);
                    result.Functions.Add(ctrlNo);
                }

                var coil = AddCoil(page, contactorTag, new PointD(x, coilY),
                    zone.ZoneName.Trim() + " 安全接触器 " + chLabel, contactorPart);
                PointD upK, downK;
                string cPin1 = (coilPins != null && coilPins.Length == 2) ? coilPins[0].Trim() : "A1";
                string cPin2 = (coilPins != null && coilPins.Length == 2) ? coilPins[1].Trim() : "A2";
                AlignVerticalTwoPin(coil, x, coilY, cPin1, cPin2, out upK, out downK);
                if (String.IsNullOrWhiteSpace(contactorPart))
                    MarkPending(coil, zone.ZoneName.Trim() + " 安全接触器", new PointD(3, -5));
                ArrangeLeftLabels(coil, -6, 3, 2.8, 1.4);
                result.Functions.Add(coil);

                var ipRet = AddInterruptionDown(page, coilReturnNet, new PointD(x, bottomY));
                result.Interruptions.Add(ipRet);
            }

            private static void DrawSingleStoContactLane(Page page, CircuitBlockResult result, double grid,
                string ownerTag, string[] contactPins, string feedNet, string stoNet, bool isStar,
                string description, double x, double topY, double contactY, double bottomY)
            {
                var ipFeed = AddInterruptionUp(page, feedNet, new PointD(x, topY));
                var contact = AddContactNO(page, ownerTag, new PointD(x, contactY), description, contactPins);
                PointD up, down;
                AlignVerticalTwoPin(contact, x, contactY, contactPins[0].Trim(), contactPins[1].Trim(), out up, out down);
                ArrangeLeftLabels(contact, -6, 7.5, 2.6, 1.4);
                var ipSto = AddInterruptionDown(page, stoNet, new PointD(x, bottomY), isStar);
                AddWireNumber(page, stoNet, new PointD(x, Snap((down.Y + bottomY) / 2.0, grid)));

                result.Functions.Add(contact);
                result.Interruptions.Add(ipFeed);
                result.Interruptions.Add(ipSto);
                result.Ports["sto:" + stoNet] = ipSto.Location;
            }

            private static void PlaceSafetyWarningBox(Page page, SafetySystemConfig config,
                double left, double bottom, double right, double top)
            {
                string cat = String.IsNullOrWhiteSpace(config.SafetyCategoryNote)
                    ? "PL d / Cat. 3" : config.SafetyCategoryNote.Trim();
                string warning = "安全等级: " + cat + "\n双通道独立核对，严禁短接 CH1/CH2\nSTO、EDM 反馈与复位按规范验收";
                AddWarningBox(page, new PointD(left, bottom), new PointD(right, top), warning, 2.0);
            }
        }
    }
}

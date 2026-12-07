using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
#if !EPLAN_PLANNING_ONLY
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
#endif

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        // =====================================================================
        // 2. Multi-Zone Heating + Temperature Sensing + Power Monitoring Types
        // =====================================================================

        public enum HeatingPhaseMode
        {
            SinglePhase1P = 1,
            SinglePhase2P = 2,
            ThreePhase3P = 3
        }

        public enum HeatingSwitchKind
        {
            SolidStateRelay = 0,
            Contactor = 1,
            ThyristorController = 2
        }

        public enum TempSensorKind
        {
            None = 0,
            Pt100ThreeWire = 1,
            Thermocouple = 2
        }

        public enum ThreePhaseHeaterWiring
        {
            Star = 0,
            Delta = 1
        }

        public sealed class HeatingZoneSpec
        {
            public string ZoneId, ZoneName;
            public double PowerKw;
            public HeatingPhaseMode PhaseMode = HeatingPhaseMode.SinglePhase1P;
            public HeatingSwitchKind SwitchKind = HeatingSwitchKind.SolidStateRelay;
            public ThreePhaseHeaterWiring ThreePhaseWiring = ThreePhaseHeaterWiring.Star;
            public bool IncludePe = true;
            public string[] IncomingNets;
            // Optional upstream miniature circuit breaker QF.
            public string BreakerTag, BreakerPart;
            public string[] BreakerPins;
            // Optional fuse protection FU (e.g. semiconductor fast fuse gR).
            public string FuseTag, FusePart;
            public string[] FusePins;
            // Power switching actuator: SSR, contactor, or thyristor controller.
            public string SwitchTag, SwitchPart, SwitchDescription, SwitchSymbol;
            public int SwitchSymbolVariant = 0;
            public string[] SwitchPowerPins, SwitchControlPins;
            public string ControlCommandNet, ControlCommonNet;
            public string[] ThyristorAuxSupplyNets, ThyristorAuxSupplyPins;
            // Optional current transformer TA for current/power monitoring.
            public string CurrentTransformerTag, CurrentTransformerPart, CurrentTransformerSymbol;
            public string CurrentTransformerStripTag;
            public string[] CurrentTransformerSecondaryPins = new[] { "S1", "S2" };
            public string[] CurrentTransformerTerminals, CurrentTransformerNets;
            // Output power terminal strip and high-temperature cable CABDL.
            public string OutputStripTag;
            public string[] OutputTerminals;
            public string CableTag, CablePart;
            public string CableType = "硅橡胶耐高温电缆";
            public double? CableLengthMeters;
            public int CableWireCount;
            public string[] CableCoreIds;
            // Heating tube load HE / JR (native IEC heating resistor symbol, never blank blackbox).
            public string HeaterTag, HeaterPart, HeaterDescription, HeaterSymbol, HeaterLocation;
            public int HeaterSymbolVariant = 0;
            public string[] HeaterPins;
            // Optional temperature sensor (PT100 three-wire or thermocouple two-wire) with dedicated terminals.
            public TempSensorKind TempSensorKind = TempSensorKind.None;
            public string TempSensorTag, TempSensorPart, TempSensorDescription, TempSensorSymbol;
            public string TempSensorStripTag;
            public string[] TempSensorPins, TempSensorTerminals, TempSensorNets;
            public string TempSensorCableTag, TempSensorCableType;
        }

        public sealed class HeatingZoneBatchConfig
        {
            public string Plant = "LINE";
            public string CabinetLocation = "C1";
            public string PlotFrame = "STANDARD_IEC_A4_LANDSCAPE";
            public int StartPageNumber = 120;
            public string PageTitlePrefix = "加热控制回路";
            public double AreaLeft = 16, AreaRight = 400, AreaBottom = 36, AreaTop = 280, GridMm = 4;
            public double LeftReserveMm = 24, RightReserveMm = 24, MarginMm = 8;
            public int MinColumnsPerPage = 4, MaxColumnsPerPage = 6;
            public bool BalanceLastPage = true;
            public string DefaultPeNet = "PE";
            public string DefaultMeasurementStripTag;
            public HeatingZoneSpec[] Zones;
        }

        public sealed class HeatingColumnPlan
        {
            public int ZoneIndex, ColumnIndexOnPage;
            public string ZoneId, ZoneName;
            public HeatingPhaseMode PhaseMode;
            public HeatingSwitchKind SwitchKind;
            public TempSensorKind TempSensorKind;
            public double ColumnX, RequiredPitchMm;
            public int LiveConductorCount, TotalConductorCount;
            public bool HasBreaker, HasFuse, HasCurrentTransformer, HasTempSensor, IncludePe;
            public double IncomingY, BreakerY, FuseY, SwitchY, CurrentTransformerY, OutputTerminalY, CableY, HeaterY;
            public double SensorX, SensorTerminalY, SensorElementY;
            public string[] ResolvedIncomingNets, ResolvedCableCoreIds, ResolvedHeaterPins;
        }

        public sealed class HeatingPagePlan
        {
            public int PageNumber;
            public string PageCounter, PageTitle;
            public double ColumnPitchMm;
            public double[] ColumnXs;
            public HeatingColumnPlan[] Columns;
        }

        public sealed class HeatingZonePaginationPlan
        {
            public double AreaLeft, AreaRight, AreaBottom, AreaTop, GridMm;
            public int TotalZones, TotalPages, SinglePhaseZones, ThreePhaseZones;
            public int TempSensorCount, CurrentTransformerCount;
            public HeatingPagePlan[] Pages;
        }


        // =====================================================================
        // 2. Pure Planning Helpers (Shared by Offline Planner & EPLAN Builder)
        // =====================================================================

        private static bool PlannerFinite(double value)
        {
            return !Double.IsNaN(value) && !Double.IsInfinity(value);
        }

        private static double PlannerSnapUp(double value, double grid)
        {
            return Math.Ceiling((value - 1e-9) / grid) * grid;
        }

        private static double PlannerSnapDown(double value, double grid)
        {
            return Math.Floor((value + 1e-9) / grid) * grid;
        }

        private static double PlannerSnapNearest(double value, double grid)
        {
            return Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid;
        }

        private static void PlannerRequireNonEmpty(string value, string description)
        {
            if (String.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Missing required parameter: " + description + ".");
        }

        private static void PlannerRequireDistinctList(string[] values, int expectedCount, string description)
        {
            if (values == null || values.Length != expectedCount)
                throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                    "{0} requires exactly {1} entries.", description, expectedCount));
            if (values.Any(String.IsNullOrWhiteSpace))
                throw new ArgumentException(description + " cannot contain blank entries.");
            if (values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length)
                throw new ArgumentException(description + " entries must be distinct.");
        }

        private static void PlannerRequireDistinctStrings(IEnumerable<string> values, string description)
        {
            var list = values.Where(v => !String.IsNullOrWhiteSpace(v)).ToArray();
            if (list.Distinct(StringComparer.OrdinalIgnoreCase).Count() != list.Length)
                throw new ArgumentException(description + " must be distinct.");
        }

        private static void PlannerValidateLocalTerminals(string[] terminals, int expectedCount, string description)
        {
            PlannerRequireDistinctList(terminals, expectedCount, description);
            if (terminals.Any(t => t.IndexOfAny(new[] { ':', '+', '=', '/', '\\' }) >= 0))
                throw new ArgumentException(description + " must use local terminal designations without delimiters.");
        }

        private static bool PlannerIsProtectiveName(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return false;
            return Regex.IsMatch(value,
                @"(?:^|[^A-Z])(?:(?:PEN|PE|GN[ /-]?YE|YE[ /-]?GN)(?:[0-9]*$|(?:_|-)[0-9]+$|(?=[/\s,;:)\]]|$)))|黄绿|绿黄|⏚|保护接地",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static void PlannerValidateFrame(double left, double right, double bottom, double top, double grid,
            double minWidth, double minHeight)
        {
            if (!PlannerFinite(left) || !PlannerFinite(right) || !PlannerFinite(bottom) || !PlannerFinite(top) ||
                !PlannerFinite(grid) || grid <= 0)
                throw new ArgumentException("Supply finite drawing frame bounds and a positive grid size.");
            if (right - left < minWidth || top - bottom < minHeight)
                throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                    "Usable drawing area ({0:0.#} x {1:0.#} mm) is smaller than the minimum required ({2:0.#} x {3:0.#} mm).",
                    right - left, top - bottom, minWidth, minHeight));
        }

        private static string FormatPageCounter(int pageNumber)
        {
            return pageNumber.ToString("D3", CultureInfo.InvariantCulture);
        }

        private static string[] AllocateSequentialTerminals(string stripTag, int count, Dictionary<string, int> counters)
        {
            int next;
            if (!counters.TryGetValue(stripTag, out next)) next = 1;
            var result = new string[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = next.ToString(CultureInfo.InvariantCulture);
                next++;
            }
            counters[stripTag] = next;
            return result;
        }

        // =====================================================================
        // 4. Multi-Zone Heating Pagination Logic (AutoColumns, 1-24+ Zones)
        // =====================================================================

        private static int HeatingLiveConductorCount(HeatingPhaseMode mode)
        {
            switch (mode)
            {
                case HeatingPhaseMode.SinglePhase1P: return 2; // L + N
                case HeatingPhaseMode.SinglePhase2P: return 2; // L1 + L2 (or L + N)
                case HeatingPhaseMode.ThreePhase3P: return 3;  // L1 + L2 + L3
                default: throw new ArgumentOutOfRangeException("PhaseMode");
            }
        }

        private static int HeatingProtectedPoleCount(HeatingPhaseMode mode)
        {
            switch (mode)
            {
                case HeatingPhaseMode.SinglePhase1P: return 1;
                case HeatingPhaseMode.SinglePhase2P: return 2;
                case HeatingPhaseMode.ThreePhase3P: return 3;
                default: throw new ArgumentOutOfRangeException("PhaseMode");
            }
        }

        private static int TempSensorConductorCount(TempSensorKind kind)
        {
            switch (kind)
            {
                case TempSensorKind.None: return 0;
                case TempSensorKind.Pt100ThreeWire: return 3;
                case TempSensorKind.Thermocouple: return 2;
                default: throw new ArgumentOutOfRangeException("TempSensorKind");
            }
        }

        private static double HeatingZoneRequiredPitchMm(HeatingZoneSpec zone)
        {
            double basePitch = zone.PhaseMode == HeatingPhaseMode.ThreePhase3P ? 80.0 : 56.0;
            if (!String.IsNullOrWhiteSpace(zone.CurrentTransformerTag)) basePitch += 4.0;
            if (zone.TempSensorKind != TempSensorKind.None) basePitch += 4.0;
            return basePitch;
        }

        private static string[] ResolveHeatingIncomingNets(HeatingZoneSpec zone, string defaultPeNet)
        {
            int liveCount = HeatingLiveConductorCount(zone.PhaseMode);
            if (zone.IncomingNets == null || zone.IncomingNets.Length == 0)
                throw new ArgumentException("Heating zone " + zone.ZoneId + " requires IncomingNets.");
            if (zone.IncomingNets.Any(String.IsNullOrWhiteSpace))
                throw new ArgumentException("Heating zone " + zone.ZoneId + " contains blank IncomingNets.");

            if (!zone.IncludePe)
            {
                PlannerRequireDistinctList(zone.IncomingNets, liveCount, zone.ZoneId + ".IncomingNets");
                if (zone.IncomingNets.Any(PlannerIsProtectiveName))
                    throw new ArgumentException("Heating zone " + zone.ZoneId + " live IncomingNets cannot contain PE.");
                return zone.IncomingNets.ToArray();
            }

            string[] resolved;
            if (zone.IncomingNets.Length == liveCount)
            {
                string pe = String.IsNullOrWhiteSpace(defaultPeNet) ? "PE" : defaultPeNet;
                resolved = zone.IncomingNets.Concat(new[] { pe }).ToArray();
            }
            else if (zone.IncomingNets.Length == liveCount + 1)
            {
                resolved = zone.IncomingNets.ToArray();
            }
            else
            {
                throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                    "Heating zone {0} expects {1} live nets (or {2} with PE).",
                    zone.ZoneId, liveCount, liveCount + 1));
            }

            PlannerRequireDistinctStrings(resolved, zone.ZoneId + ".IncomingNets");
            if (resolved.Take(liveCount).Any(PlannerIsProtectiveName))
                throw new ArgumentException("Heating zone " + zone.ZoneId + " live IncomingNets cannot contain PE.");
            if (!PlannerIsProtectiveName(resolved[liveCount]))
                throw new ArgumentException("Heating zone " + zone.ZoneId + " final incoming net must designate PE when IncludePe is true.");
            return resolved;
        }

        private static string[] ResolveHeatingCableCores(HeatingZoneSpec zone, int totalConductors)
        {
            if (zone.CableCoreIds != null && zone.CableCoreIds.Length > 0)
            {
                PlannerRequireDistinctList(zone.CableCoreIds, totalConductors, zone.ZoneId + ".CableCoreIds");
                return zone.CableCoreIds.ToArray();
            }
            var cores = new string[totalConductors];
            int live = HeatingLiveConductorCount(zone.PhaseMode);
            for (int i = 0; i < live; i++)
                cores[i] = (i + 1).ToString(CultureInfo.InvariantCulture);
            if (zone.IncludePe)
                cores[live] = "GNYE";
            return cores;
        }

        private static string[] ResolveHeaterPins(HeatingZoneSpec zone)
        {
            int live = HeatingLiveConductorCount(zone.PhaseMode);
            if (zone.HeaterPins != null && zone.HeaterPins.Length > 0)
            {
                if (zone.HeaterPins.Length != live && !(zone.IncludePe && zone.HeaterPins.Length == live + 1))
                    throw new ArgumentException("Heating zone " + zone.ZoneId + ".HeaterPins count does not match phase mode.");
                PlannerRequireDistinctStrings(zone.HeaterPins, zone.ZoneId + ".HeaterPins");
                return zone.HeaterPins.ToArray();
            }
            if (zone.PhaseMode == HeatingPhaseMode.ThreePhase3P)
                return zone.IncludePe ? new[] { "U", "V", "W", "PE" } : new[] { "U", "V", "W" };
            return zone.IncludePe ? new[] { "1", "2", "PE" } : new[] { "1", "2" };
        }

        private static void ValidateHeatingBatch(HeatingZoneBatchConfig config,
            out string[][] resolvedIncoming, out string[][] resolvedCores, out string[][] resolvedHeaterPins)
        {
            if (config == null) throw new ArgumentNullException("config");
            if (config.StartPageNumber < 10 || config.StartPageNumber > 749)
                throw new ArgumentOutOfRangeException("StartPageNumber", "Heating pages must reside in the schematic band.");
            PlannerRequireNonEmpty(config.Plant, "Plant");
            PlannerRequireNonEmpty(config.CabinetLocation, "CabinetLocation");
            if (config.MinColumnsPerPage < 1 || config.MaxColumnsPerPage < config.MinColumnsPerPage || config.MaxColumnsPerPage > 12)
                throw new ArgumentOutOfRangeException("MaxColumnsPerPage", "Columns per page must satisfy 1 <= MinColumnsPerPage <= MaxColumnsPerPage <= 12.");
            if (!PlannerFinite(config.LeftReserveMm) || !PlannerFinite(config.RightReserveMm) || !PlannerFinite(config.MarginMm) ||
                config.LeftReserveMm < 0 || config.RightReserveMm < 0 || config.MarginMm < 0)
                throw new ArgumentOutOfRangeException("MarginMm", "Reserves and margins must be finite and nonnegative.");
            PlannerValidateFrame(config.AreaLeft + config.LeftReserveMm, config.AreaRight - config.RightReserveMm,
                config.AreaBottom, config.AreaTop, config.GridMm, 60.0, 200.0);
            if (config.Zones == null || config.Zones.Length == 0)
                throw new ArgumentException("Supply at least one heating zone in HeatingZoneBatchConfig.Zones.");

            var zoneIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var heaterTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cableTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var switchTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var breakerTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fuseTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ctTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tempSensorTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedStripTerminals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sensorNets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ctNets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            resolvedIncoming = new string[config.Zones.Length][];
            resolvedCores = new string[config.Zones.Length][];
            resolvedHeaterPins = new string[config.Zones.Length][];

            for (int i = 0; i < config.Zones.Length; i++)
            {
                var z = config.Zones[i];
                if (z == null) throw new ArgumentException("Heating zone entry at index " + i + " is null.");
                if (!Enum.IsDefined(typeof(HeatingPhaseMode), z.PhaseMode))
                    throw new ArgumentOutOfRangeException("PhaseMode");
                if (!Enum.IsDefined(typeof(HeatingSwitchKind), z.SwitchKind))
                    throw new ArgumentOutOfRangeException("SwitchKind");
                if (!Enum.IsDefined(typeof(TempSensorKind), z.TempSensorKind))
                    throw new ArgumentOutOfRangeException("TempSensorKind");
                if (!Enum.IsDefined(typeof(ThreePhaseHeaterWiring), z.ThreePhaseWiring))
                    throw new ArgumentOutOfRangeException("ThreePhaseWiring");
                if (Double.IsNaN(z.PowerKw) || Double.IsInfinity(z.PowerKw) || z.PowerKw < 0)
                    throw new ArgumentOutOfRangeException("PowerKw");

                PlannerRequireNonEmpty(z.ZoneId, "Zones[" + i + "].ZoneId");
                if (!zoneIds.Add(z.ZoneId))
                    throw new ArgumentException("Duplicate heating ZoneId: " + z.ZoneId);

                PlannerRequireNonEmpty(z.SwitchTag, z.ZoneId + ".SwitchTag");
                PlannerRequireNonEmpty(z.ControlCommandNet, z.ZoneId + ".ControlCommandNet");
                PlannerRequireNonEmpty(z.ControlCommonNet, z.ZoneId + ".ControlCommonNet");
                if (String.Equals(z.ControlCommandNet, z.ControlCommonNet, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Heating zone " + z.ZoneId + " ControlCommandNet and ControlCommonNet must be distinct.");
                PlannerRequireNonEmpty(z.OutputStripTag, z.ZoneId + ".OutputStripTag");
                PlannerRequireNonEmpty(z.CableTag, z.ZoneId + ".CableTag");
                PlannerRequireNonEmpty(z.CableType, z.ZoneId + ".CableType");
                PlannerRequireNonEmpty(z.HeaterTag, z.ZoneId + ".HeaterTag");

                if (!String.IsNullOrWhiteSpace(z.HeaterSymbol) &&
                    (String.Equals(z.HeaterSymbol.Trim(), "DC", StringComparison.OrdinalIgnoreCase) ||
                     String.Equals(z.HeaterSymbol.Trim(), "SPECIAL:DC", StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("Heating element " + z.HeaterTag + " must use a native IEC heating resistor symbol, never a blank DC box.");

                if (!switchTags.Add(z.SwitchTag.Trim()))
                    throw new ArgumentException("Duplicate SwitchTag across heating zones: " + z.SwitchTag);
                if (!cableTags.Add(z.CableTag.Trim()))
                    throw new ArgumentException("Duplicate CableTag across heating zones: " + z.CableTag);
                if (!heaterTags.Add(z.HeaterTag.Trim()))
                    throw new ArgumentException("Duplicate HeaterTag across heating zones: " + z.HeaterTag);
                if (!String.IsNullOrWhiteSpace(z.BreakerTag) && !breakerTags.Add(z.BreakerTag.Trim()))
                    throw new ArgumentException("Duplicate BreakerTag across heating zones: " + z.BreakerTag);
                if (!String.IsNullOrWhiteSpace(z.FuseTag) && !fuseTags.Add(z.FuseTag.Trim()))
                    throw new ArgumentException("Duplicate FuseTag across heating zones: " + z.FuseTag);
                if (!String.IsNullOrWhiteSpace(z.CurrentTransformerTag) && !ctTags.Add(z.CurrentTransformerTag.Trim()))
                    throw new ArgumentException("Duplicate CurrentTransformerTag across heating zones: " + z.CurrentTransformerTag);
                if (!String.IsNullOrWhiteSpace(z.TempSensorTag) && !tempSensorTags.Add(z.TempSensorTag.Trim()))
                    throw new ArgumentException("Duplicate TempSensorTag across heating zones: " + z.TempSensorTag);
                if (!String.IsNullOrWhiteSpace(z.TempSensorCableTag) && !cableTags.Add(z.TempSensorCableTag.Trim()))
                    throw new ArgumentException("Duplicate TempSensorCableTag across heating zones: " + z.TempSensorCableTag);

                var localDeviceTags = new List<string> { z.SwitchTag, z.OutputStripTag, z.CableTag, z.HeaterTag };
                if (!String.IsNullOrWhiteSpace(z.BreakerTag)) localDeviceTags.Add(z.BreakerTag);
                if (!String.IsNullOrWhiteSpace(z.FuseTag)) localDeviceTags.Add(z.FuseTag);
                if (!String.IsNullOrWhiteSpace(z.CurrentTransformerTag)) localDeviceTags.Add(z.CurrentTransformerTag);
                if (!String.IsNullOrWhiteSpace(z.TempSensorTag)) localDeviceTags.Add(z.TempSensorTag);
                PlannerRequireDistinctStrings(localDeviceTags, z.ZoneId + " device tags");

                int liveCount = HeatingLiveConductorCount(z.PhaseMode);
                int poles = HeatingProtectedPoleCount(z.PhaseMode);
                int totalConductors = liveCount + (z.IncludePe ? 1 : 0);

                resolvedIncoming[i] = ResolveHeatingIncomingNets(z, config.DefaultPeNet);
                PlannerValidateLocalTerminals(z.OutputTerminals, totalConductors, z.ZoneId + ".OutputTerminals");
                foreach (string ot in z.OutputTerminals)
                {
                    string termKey = z.OutputStripTag.Trim() + ":" + ot.Trim();
                    if (!usedStripTerminals.Add(termKey))
                        throw new ArgumentException("Duplicate output terminal across heating zones: " + termKey);
                }
                if (z.CableWireCount > 0 && z.CableWireCount < totalConductors)
                    throw new ArgumentException("Heating zone " + z.ZoneId + ".CableWireCount is smaller than required conductors.");
                if (z.CableLengthMeters.HasValue && (!PlannerFinite(z.CableLengthMeters.Value) || z.CableLengthMeters.Value <= 0))
                    throw new ArgumentException("Heating zone " + z.ZoneId + ".CableLengthMeters must be positive.");
                resolvedCores[i] = ResolveHeatingCableCores(z, totalConductors);
                resolvedHeaterPins[i] = ResolveHeaterPins(z);

                if (z.BreakerPins != null && z.BreakerPins.Length > 0)
                    PlannerRequireDistinctList(z.BreakerPins, 2 * poles, z.ZoneId + ".BreakerPins");
                if (z.FusePins != null && z.FusePins.Length > 0)
                    PlannerRequireDistinctList(z.FusePins, 2 * poles, z.ZoneId + ".FusePins");
                if (z.SwitchPowerPins != null && z.SwitchPowerPins.Length > 0)
                    PlannerRequireDistinctList(z.SwitchPowerPins, 2 * poles, z.ZoneId + ".SwitchPowerPins");
                if (z.SwitchControlPins != null && z.SwitchControlPins.Length > 0)
                    PlannerRequireDistinctList(z.SwitchControlPins, 2, z.ZoneId + ".SwitchControlPins");
                if (z.ThyristorAuxSupplyNets != null && z.ThyristorAuxSupplyNets.Length > 0)
                {
                    if (z.SwitchKind != HeatingSwitchKind.ThyristorController)
                        throw new ArgumentException("ThyristorAuxSupplyNets applies only to HeatingSwitchKind.ThyristorController in " + z.ZoneId + ".");
                    PlannerRequireDistinctList(z.ThyristorAuxSupplyNets, 2, z.ZoneId + ".ThyristorAuxSupplyNets");
                    if (z.ThyristorAuxSupplyPins != null && z.ThyristorAuxSupplyPins.Length > 0)
                        PlannerRequireDistinctList(z.ThyristorAuxSupplyPins, 2, z.ZoneId + ".ThyristorAuxSupplyPins");
                }

                if (!String.IsNullOrWhiteSpace(z.CurrentTransformerTag))
                {
                    PlannerRequireDistinctList(z.CurrentTransformerSecondaryPins, 2, z.ZoneId + ".CurrentTransformerSecondaryPins");
                    PlannerRequireDistinctList(z.CurrentTransformerNets, 2, z.ZoneId + ".CurrentTransformerNets");
                    foreach (string net in z.CurrentTransformerNets)
                        if (!ctNets.Add(net))
                            throw new ArgumentException("Duplicate current transformer net across heating zones: " + net);
                    if (z.CurrentTransformerTerminals != null && z.CurrentTransformerTerminals.Length > 0)
                    {
                        PlannerValidateLocalTerminals(z.CurrentTransformerTerminals, 2, z.ZoneId + ".CurrentTransformerTerminals");
                        string ctStripScope = !String.IsNullOrWhiteSpace(z.CurrentTransformerStripTag)
                            ? z.CurrentTransformerStripTag.Trim()
                            : (!String.IsNullOrWhiteSpace(config.DefaultMeasurementStripTag) ? config.DefaultMeasurementStripTag.Trim() : null);
                        if (!String.IsNullOrWhiteSpace(ctStripScope))
                        {
                            foreach (string ctTerm in z.CurrentTransformerTerminals)
                            {
                                string ctKey = ctStripScope + ":" + ctTerm.Trim();
                                if (!usedStripTerminals.Add(ctKey))
                                    throw new ArgumentException("Duplicate current transformer terminal across heating zones: " + ctKey);
                            }
                        }
                    }
                }

                if (z.TempSensorKind != TempSensorKind.None)
                {
                    int wireCount = TempSensorConductorCount(z.TempSensorKind);
                    PlannerRequireNonEmpty(z.TempSensorTag, z.ZoneId + ".TempSensorTag");
                    PlannerRequireNonEmpty(z.TempSensorStripTag, z.ZoneId + ".TempSensorStripTag");
                    if (String.Equals(z.TempSensorStripTag, z.OutputStripTag, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Heating zone " + z.ZoneId + " temperature sensor strip must be independent from the power OutputStripTag.");
                    PlannerValidateLocalTerminals(z.TempSensorTerminals, wireCount, z.ZoneId + ".TempSensorTerminals");
                    foreach (string st in z.TempSensorTerminals)
                    {
                        string stKey = z.TempSensorStripTag.Trim() + ":" + st.Trim();
                        if (!usedStripTerminals.Add(stKey))
                            throw new ArgumentException("Duplicate temperature sensor terminal across heating zones: " + stKey);
                    }
                    PlannerRequireDistinctList(z.TempSensorNets, wireCount, z.ZoneId + ".TempSensorNets");
                    foreach (string net in z.TempSensorNets)
                        if (!sensorNets.Add(net))
                            throw new ArgumentException("Duplicate temperature sensor net across heating zones: " + net);
                    if (z.TempSensorPins != null && z.TempSensorPins.Length > 0)
                        PlannerRequireDistinctList(z.TempSensorPins, wireCount, z.ZoneId + ".TempSensorPins");
                }
            }
        }

        private static bool CanFitHeatingSlice(HeatingZoneBatchConfig config, int start, int count, out double[] columnXs, out double pitchMm)
        {
            columnXs = null;
            pitchMm = 0;
            if (count < 1 || count > config.MaxColumnsPerPage) return false;

            double minPitch = 0;
            bool has3P = false;
            for (int i = 0; i < count; i++)
            {
                var z = config.Zones[start + i];
                double req = HeatingZoneRequiredPitchMm(z);
                if (req > minPitch) minPitch = req;
                if (z.PhaseMode == HeatingPhaseMode.ThreePhase3P) has3P = true;
            }
            double maxPitch = has3P ? Math.Max(minPitch, 112.0) : Math.Max(minPitch, 88.0);
            double left = config.AreaLeft + config.LeftReserveMm;
            double right = config.AreaRight - config.RightReserveMm;

            try
            {
                columnXs = AutoColumns(left, right, count, config.GridMm, minPitch, maxPitch, config.MarginMm);
                pitchMm = count > 1 ? (columnXs[1] - columnXs[0]) : (right - left);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>
        /// Plans 1–24+ single-phase and three-phase heating zones across schematic pages at 4–6 columns per page
        /// using <see cref="AutoColumns"/>. Pure geometry &amp; validation with zero EPLAN host mutation.
        /// </summary>
        public static HeatingZonePaginationPlan PlanHeatingZonePagination(HeatingZoneBatchConfig config)
        {
            string[][] resolvedIncoming, resolvedCores, resolvedHeaterPins;
            ValidateHeatingBatch(config, out resolvedIncoming, out resolvedCores, out resolvedHeaterPins);

            int total = config.Zones.Length;
            var pageRanges = new List<int>(); // stores count of zones on each page
            int cursor = 0;
            while (cursor < total)
            {
                int remaining = total - cursor;
                int maxTry = Math.Min(remaining, config.MaxColumnsPerPage);
                int chosen = 0;
                double[] xs;
                double pitch;
                for (int candidate = maxTry; candidate >= 1; candidate--)
                {
                    if (CanFitHeatingSlice(config, cursor, candidate, out xs, out pitch))
                    {
                        chosen = candidate;
                        break;
                    }
                }
                if (chosen == 0)
                    throw new ArgumentException("Heating zone " + config.Zones[cursor].ZoneId +
                        " does not fit in the configured drawing frame width.");
                pageRanges.Add(chosen);
                cursor += chosen;
            }

            // Re-balance the last two pages when the tail page is sparse, keeping sequential zone order intact.
            if (config.BalanceLastPage && pageRanges.Count >= 2)
            {
                int lastIdx = pageRanges.Count - 1;
                int prevIdx = lastIdx - 1;
                int prevCount = pageRanges[prevIdx];
                int lastCount = pageRanges[lastIdx];
                int combined = prevCount + lastCount;
                int prevStart = total - combined;
                int idealPrev = (combined + 1) / 2;
                int idealLast = combined - idealPrev;
                if (lastCount < config.MinColumnsPerPage && idealPrev != prevCount && idealLast > lastCount)
                {
                    double[] xs1, xs2;
                    double p1, p2;
                    if (CanFitHeatingSlice(config, prevStart, idealPrev, out xs1, out p1) &&
                        CanFitHeatingSlice(config, prevStart + idealPrev, idealLast, out xs2, out p2))
                    {
                        pageRanges[prevIdx] = idealPrev;
                        pageRanges[lastIdx] = idealLast;
                    }
                }
            }

            // Compute vertical row anchors snapped to the page grid.
            double grid = config.GridMm;
            double top = PlannerSnapDown(config.AreaTop, grid);
            double bottom = PlannerSnapUp(config.AreaBottom, grid);
            double spanY = top - bottom;
            double incomingY = PlannerSnapDown(top - 8.0, grid);
            double breakerY = PlannerSnapNearest(top - spanY * 0.16, grid);
            double fuseY = PlannerSnapNearest(top - spanY * 0.28, grid);
            double switchY = PlannerSnapNearest(top - spanY * 0.41, grid);
            double ctY = PlannerSnapNearest(top - spanY * 0.54, grid);
            double termY = PlannerSnapNearest(top - spanY * 0.66, grid);
            double cableY = PlannerSnapNearest(top - spanY * 0.76, grid);
            double heaterY = PlannerSnapUp(bottom + 28.0, grid);
            double sensorTermY = PlannerSnapNearest(termY - 12.0, grid);
            double sensorElemY = heaterY;

            var pages = new List<HeatingPagePlan>();
            int zoneOffset = 0;
            int singlePhaseCount = 0, threePhaseCount = 0, sensorCount = 0, ctCount = 0;

            for (int p = 0; p < pageRanges.Count; p++)
            {
                int count = pageRanges[p];
                double[] columnXs;
                double pitchMm;
                if (!CanFitHeatingSlice(config, zoneOffset, count, out columnXs, out pitchMm))
                    throw new InvalidOperationException("Failed to resolve planned AutoColumns for heating page " + (p + 1) + ".");

                int pageNum = config.StartPageNumber + p;
                string counter = FormatPageCounter(pageNum);
                var columns = new HeatingColumnPlan[count];

                for (int c = 0; c < count; c++)
                {
                    int idx = zoneOffset + c;
                    var z = config.Zones[idx];
                    int live = HeatingLiveConductorCount(z.PhaseMode);
                    int totalCond = live + (z.IncludePe ? 1 : 0);
                    bool hasBreaker = !String.IsNullOrWhiteSpace(z.BreakerTag);
                    bool hasFuse = !String.IsNullOrWhiteSpace(z.FuseTag);
                    bool hasCt = !String.IsNullOrWhiteSpace(z.CurrentTransformerTag);
                    bool hasSensor = z.TempSensorKind != TempSensorKind.None;

                    if (z.PhaseMode == HeatingPhaseMode.ThreePhase3P) threePhaseCount++;
                    else singlePhaseCount++;
                    if (hasSensor) sensorCount++;
                    if (hasCt) ctCount++;

                    double colX = columnXs[c];
                    double lastPowerX = colX + (totalCond - 1) * 8.0;
                    double sensorX = PlannerSnapUp(lastPowerX + 12.0, grid);

                    columns[c] = new HeatingColumnPlan
                    {
                        ZoneIndex = idx,
                        ColumnIndexOnPage = c,
                        ZoneId = z.ZoneId,
                        ZoneName = String.IsNullOrWhiteSpace(z.ZoneName) ? z.ZoneId : z.ZoneName,
                        PhaseMode = z.PhaseMode,
                        SwitchKind = z.SwitchKind,
                        TempSensorKind = z.TempSensorKind,
                        ColumnX = colX,
                        RequiredPitchMm = HeatingZoneRequiredPitchMm(z),
                        LiveConductorCount = live,
                        TotalConductorCount = totalCond,
                        HasBreaker = hasBreaker,
                        HasFuse = hasFuse,
                        HasCurrentTransformer = hasCt,
                        HasTempSensor = hasSensor,
                        IncludePe = z.IncludePe,
                        IncomingY = incomingY,
                        BreakerY = breakerY,
                        FuseY = fuseY,
                        SwitchY = switchY,
                        CurrentTransformerY = ctY,
                        OutputTerminalY = termY,
                        CableY = cableY,
                        HeaterY = heaterY,
                        SensorX = sensorX,
                        SensorTerminalY = sensorTermY,
                        SensorElementY = sensorElemY,
                        ResolvedIncomingNets = resolvedIncoming[idx],
                        ResolvedCableCoreIds = resolvedCores[idx],
                        ResolvedHeaterPins = resolvedHeaterPins[idx]
                    };
                }

                string firstLabel = columns[0].ZoneId;
                string lastLabel = columns[count - 1].ZoneId;
                string suffix = count == 1 ? firstLabel : (firstLabel + "–" + lastLabel);
                string title = String.IsNullOrWhiteSpace(config.PageTitlePrefix)
                    ? suffix
                    : config.PageTitlePrefix + "（" + suffix + "）";

                pages.Add(new HeatingPagePlan
                {
                    PageNumber = pageNum,
                    PageCounter = counter,
                    PageTitle = title,
                    ColumnPitchMm = pitchMm,
                    ColumnXs = columnXs,
                    Columns = columns
                });

                zoneOffset += count;
            }

            return new HeatingZonePaginationPlan
            {
                AreaLeft = config.AreaLeft,
                AreaRight = config.AreaRight,
                AreaBottom = config.AreaBottom,
                AreaTop = config.AreaTop,
                GridMm = grid,
                TotalZones = total,
                TotalPages = pages.Count,
                SinglePhaseZones = singlePhaseCount,
                ThreePhaseZones = threePhaseCount,
                TempSensorCount = sensorCount,
                CurrentTransformerCount = ctCount,
                Pages = pages.ToArray()
            };
        }

#if !EPLAN_PLANNING_ONLY
        // =====================================================================
        // 4. Native EPLAN Electric P8 Multi-Zone Heating Builder
        // =====================================================================

        public sealed class HeatingZoneBuildResult
        {
            public HeatingZonePaginationPlan Plan;
            public EplanApiToolkit.CableCoreMap CoreMap;
            public readonly List<Page> Pages = new List<Page>();
            public readonly List<CircuitBlockResult> ZoneResults = new List<CircuitBlockResult>();
            public readonly List<LocationBox> LocationBoxes = new List<LocationBox>();
        }

        private static SymbolVariant ResolveNativeIecVariant(Page page, string preferredSymbol, int preferredVariant,
            string[] fallbackSymbols, int minPins, bool requireVerticalThrough)
        {
            var library = page.Project.SymbolLibraries.FirstOrDefault(item =>
                String.Equals(item.Name, "IEC_symbol", StringComparison.OrdinalIgnoreCase));
            if (library == null)
                throw new InvalidOperationException("Project is missing the standard IEC_symbol library.");

            var candidates = new List<Tuple<string, int>>();
            if (!String.IsNullOrWhiteSpace(preferredSymbol))
                candidates.Add(Tuple.Create(preferredSymbol.Trim(), preferredVariant));
            if (fallbackSymbols != null)
            {
                foreach (string sym in fallbackSymbols)
                {
                    if (!String.IsNullOrWhiteSpace(sym))
                        candidates.Add(Tuple.Create(sym.Trim(), 0));
                }
            }

            foreach (var candidate in candidates)
            {
                var symbol = library.Symbols.FirstOrDefault(s =>
                    String.Equals(s.Name, candidate.Item1, StringComparison.OrdinalIgnoreCase));
                if (symbol == null) continue;
                var orderedVariants = symbol.Variants
                    .OrderBy(v => v.VariantNr == candidate.Item2 ? 0 : 1)
                    .ThenBy(v => v.VariantNr);
                foreach (var variant in orderedVariants)
                {
                    var pins = variant.ConnectionPoints;
                    if (pins.Length < minPins) continue;
                    if (requireVerticalThrough)
                    {
                        bool hasUp = pins.Any(p => p.Direction == PinBase.Directions.Up);
                        bool hasDown = pins.Any(p => p.Direction == PinBase.Directions.Down);
                        if (!hasUp || !hasDown) continue;
                    }
                    return variant;
                }
            }

            throw new InvalidOperationException("No matching native IEC_symbol variant was found (tried: " +
                String.Join(", ", candidates.Select(c => c.Item1).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()) + ").");
        }

        // =====================================================================
        // 6. Native EPLAN Heating Zone Page Builder
        // =====================================================================

        private static string[] DefaultPolePins(int poles, string[] supplied)
        {
            if (supplied != null && supplied.Length == 2 * poles) return supplied;
            var pins = new string[2 * poles];
            for (int i = 0; i < 2 * poles; i++)
                pins[i] = (i + 1).ToString(CultureInfo.InvariantCulture);
            return pins;
        }

        private static string[] DefaultControlPins(HeatingSwitchKind kind, string[] supplied)
        {
            if (supplied != null && supplied.Length == 2) return supplied;
            switch (kind)
            {
                case HeatingSwitchKind.SolidStateRelay: return new[] { "3+", "4-" };
                case HeatingSwitchKind.ThyristorController: return new[] { "IN+", "IN-" };
                default: return new[] { "A1", "A2" };
            }
        }

        private static string WrapHeatingLeftDesc(string desc, double maxWidthMm)
        {
            if (String.IsNullOrWhiteSpace(desc)) return desc;
            double limit = Math.Max(12.0, maxWidthMm);
            if (EstimateTextWidthMm(desc, 1.7) <= limit) return desc;
            return WrapTextToWidth(desc, limit, 1.7, 2);
        }

        private static PointD[] AlignMultiPoleOrSeriesPoles(Page page, CircuitBlockResult result,
            string deviceTag, string partNumber, string description, string[] preferredMultiSymbols,
            string[] singlePoleSymbols, int poles, double[] poleXs, double y, string[] pins, bool isMainElement)
        {
            var outputs = new PointD[poles];
            if (poles > 1 && preferredMultiSymbols != null && preferredMultiSymbols.Length > 0)
            {
                var library = page.Project.SymbolLibraries.FirstOrDefault(item =>
                    String.Equals(item.Name, "IEC_symbol", StringComparison.OrdinalIgnoreCase));
                if (library != null)
                {
                    foreach (string symName in preferredMultiSymbols)
                    {
                        var sym = library.Symbols.FirstOrDefault(s =>
                            String.Equals(s.Name, symName, StringComparison.OrdinalIgnoreCase));
                        if (sym == null) continue;
                        var variant = sym.Variants.OrderBy(v => v.VariantNr).FirstOrDefault(v =>
                            v.ConnectionPoints.Length == 2 * poles &&
                            v.ConnectionPoints.Count(p => p.Direction == PinBase.Directions.Up) == poles &&
                            v.ConnectionPoints.Count(p => p.Direction == PinBase.Directions.Down) == poles);
                        if (variant == null) continue;

                        // Verify native multi-pole pin X offsets match the actual poleXs (e.g. 16 mm FA2 vs 8 mm F2/SL2).
                        var upDef = variant.ConnectionPoints.Where(p => p.Direction == PinBase.Directions.Up)
                            .OrderBy(p => p.Location.X).ToArray();
                        var downDef = variant.ConnectionPoints.Where(p => p.Direction == PinBase.Directions.Down)
                            .OrderBy(p => p.Location.X).ToArray();
                        bool pitchMatches = upDef.Length == poles && downDef.Length == poles;
                        for (int p = 0; pitchMatches && p < poles; p++)
                        {
                            double expectedDx = poleXs[p] - poleXs[0];
                            double actualUpDx = upDef[p].Location.X - upDef[0].Location.X;
                            double actualDownDx = downDef[p].Location.X - downDef[0].Location.X;
                            if (Math.Abs(actualUpDx - expectedDx) > 0.01 || Math.Abs(actualDownDx - expectedDx) > 0.01)
                                pitchMatches = false;
                        }
                        if (!pitchMatches) continue;

                        var device = PlaceDevice(page, deviceTag, "IEC_symbol", variant.SymbolName, variant.VariantNr,
                            new PointD(poleXs[0], y), description, isMainElement ? partNumber : null,
                            pins, isMainElement, pendingArticle: isMainElement && String.IsNullOrWhiteSpace(partNumber));
                        int[] up = SafetyMotorDirectionPins(device, PinBase.Directions.Up, 2 * poles);
                        int[] down = SafetyMotorDirectionPins(device, PinBase.Directions.Down, 2 * poles);
                        SafetyMotorAlign(device, up[0], new PointD(poleXs[0], y));
                        for (int p = 0; p < poles; p++)
                        {
                            device.Properties.FUNC_CONNECTIONDESIGNATION[up[p] + 1] = pins[2 * p];
                            device.Properties.FUNC_CONNECTIONDESIGNATION[down[p] + 1] = pins[2 * p + 1];
                            outputs[p] = BlockPin(device, down[p]);
                        }
                        ArrangeLeftLabels(device, poleXs[0] - device.Location.X - 6.0, 4.0);
                        result.Functions.Add(device);
                        return outputs;
                    }
                }
            }

            // Place per-pole native IEC elements sharing the exact same full DT (pole 0 = main when requested).
            var singleVariant = ResolveNativeIecVariant(page, null, 0, singlePoleSymbols, 2, true);
            for (int p = 0; p < poles; p++)
            {
                bool main = isMainElement && p == 0;
                var polePins = new[] { pins[2 * p], pins[2 * p + 1] };
                var elem = PlaceDevice(page, deviceTag, "IEC_symbol", singleVariant.SymbolName, singleVariant.VariantNr,
                    new PointD(poleXs[p], y), p == 0 ? description : null, main ? partNumber : null,
                    polePins, main, pendingArticle: main && String.IsNullOrWhiteSpace(partNumber));
                SafetyMotorVertical(elem, polePins, new PointD(poleXs[p], y));
                if (p == 0) ArrangeLeftLabels(elem, -6.0, 4.0);
                int downIdx = SafetyMotorDirectionPins(elem, PinBase.Directions.Down, 2).Single();
                outputs[p] = BlockPin(elem, downIdx);
                result.Functions.Add(elem);
            }
            return outputs;
        }

        private static void PlaceHeatingLoad(Page page, CircuitBlockResult result, HeatingZoneSpec zone,
            HeatingColumnPlan col, double[] conductorXs, double leftClearMm)
        {
            string rawDesc = String.IsNullOrWhiteSpace(zone.HeaterDescription)
                ? (col.ZoneName + (zone.PowerKw > 0 ? String.Format(CultureInfo.InvariantCulture, " {0:0.##}kW", zone.PowerKw) : "") + " 加热管")
                : zone.HeaterDescription;
            string desc = WrapHeatingLeftDesc(rawDesc, leftClearMm);
            // Strictly resolve a native IEC heating resistor symbol (never a blank DC box).
            var resistorVariant = ResolveNativeIecVariant(page, zone.HeaterSymbol, zone.HeaterSymbolVariant,
                new[] { "RE", "RE_1", "HE", "EH", "R1", "R", "RST1" }, 2, true);

            if (zone.PhaseMode == HeatingPhaseMode.ThreePhase3P)
            {
                // Three linked native IEC heating resistors under one DT, star- or delta-wired.
                bool isDelta = zone.ThreePhaseWiring == ThreePhaseHeaterWiring.Delta;
                var bottomPins = new PointD[3];
                for (int p = 0; p < 3; p++)
                {
                    bool main = p == 0;
                    string basePin = col.ResolvedHeaterPins[p];
                    string topPin = isDelta && !Char.IsDigit(basePin[basePin.Length - 1]) ? (basePin + "1") : basePin;
                    string botPin = isDelta
                        ? (Char.IsDigit(basePin[basePin.Length - 1]) ? (basePin + "_2") : (basePin + "2"))
                        : ("N" + (p + 1).ToString(CultureInfo.InvariantCulture));
                    var elem = PlaceDevice(page, zone.HeaterTag, "IEC_symbol", resistorVariant.SymbolName, resistorVariant.VariantNr,
                        new PointD(conductorXs[p], col.HeaterY), main ? desc : null, main ? zone.HeaterPart : null,
                        new[] { topPin, botPin }, main, pendingArticle: main && String.IsNullOrWhiteSpace(zone.HeaterPart));
                    SafetyMotorVertical(elem, new[] { topPin, botPin }, new PointD(conductorXs[p], col.HeaterY));
                    if (main) ArrangeLeftLabels(elem, isDelta ? -10.0 : -6.0, 4.0);
                    int downIdx = SafetyMotorDirectionPins(elem, PinBase.Directions.Down, 2).Single();
                    bottomPins[p] = BlockPin(elem, downIdx);
                    result.Functions.Add(elem);
                }

                if (isDelta)
                {
                    // True 3-phase Delta (Δ) wiring: U2 -> V(x1), V2 -> W(x2), W2 -> U(x0) on distinct 4 mm grid lanes.
                    double botY = bottomPins.Min(pt => pt.Y);
                    double mid01X = (conductorXs[0] + conductorXs[1]) / 2.0;
                    double mid12X = (conductorXs[1] + conductorXs[2]) / 2.0;
                    double wrapLeftX = conductorXs[0] - 4.0;
                    double lowA = botY - 4.0;
                    double lowB = botY - 8.0;
                    double tapY1 = col.HeaterY + 8.0;
                    double tapY2 = col.HeaterY + 4.0;

                    // Phase U-V bridge: Element 0 bottom -> mid01X -> up -> tee left on x1 (tapY1).
                    BlockCorner(page, bottomPins[0], new PointD(conductorXs[0], lowA), new PointD(mid01X, lowA));
                    BlockCorner(page, new PointD(conductorXs[0], lowA), new PointD(mid01X, lowA), new PointD(mid01X, tapY1));
                    BlockCorner(page, new PointD(mid01X, lowA), new PointD(mid01X, tapY1), new PointD(conductorXs[1], tapY1));
                    AddTee(page, new PointD(conductorXs[1], tapY1), TeeStem.Left);

                    // Phase V-W bridge: Element 1 bottom -> mid12X -> up -> tee left on x2 (tapY2).
                    BlockCorner(page, bottomPins[1], new PointD(conductorXs[1], lowA), new PointD(mid12X, lowA));
                    BlockCorner(page, new PointD(conductorXs[1], lowA), new PointD(mid12X, lowA), new PointD(mid12X, tapY2));
                    BlockCorner(page, new PointD(mid12X, lowA), new PointD(mid12X, tapY2), new PointD(conductorXs[2], tapY2));
                    AddTee(page, new PointD(conductorXs[2], tapY2), TeeStem.Left);

                    // Phase W-U bridge: Element 2 bottom -> lowB -> wrapLeftX -> up -> tee left on x0 (tapY2).
                    BlockCorner(page, bottomPins[2], new PointD(conductorXs[2], lowB), new PointD(wrapLeftX, lowB));
                    BlockCorner(page, new PointD(conductorXs[2], lowB), new PointD(wrapLeftX, lowB), new PointD(wrapLeftX, tapY2));
                    BlockCorner(page, new PointD(wrapLeftX, lowB), new PointD(wrapLeftX, tapY2), new PointD(conductorXs[0], tapY2));
                    AddTee(page, new PointD(conductorXs[0], tapY2), TeeStem.Left);
                }
                else
                {
                    double starY = bottomPins.Min(pt => pt.Y) - 8.0;
                    BlockCorner(page, bottomPins[0], new PointD(conductorXs[0], starY), new PointD(conductorXs[1], starY));
                    AddTee(page, new PointD(conductorXs[1], starY), TeeStem.Up);
                    BlockCorner(page, new PointD(conductorXs[1], starY), new PointD(conductorXs[2], starY), bottomPins[2]);
                }
            }
            else
            {
                // Single-phase 1P/2P heating resistor fed on conductor 0 and returned cleanly up conductor 1.
                var elem = PlaceDevice(page, zone.HeaterTag, "IEC_symbol", resistorVariant.SymbolName, resistorVariant.VariantNr,
                    new PointD(conductorXs[0], col.HeaterY), desc, zone.HeaterPart,
                    new[] { col.ResolvedHeaterPins[0], col.ResolvedHeaterPins[1] }, true,
                    pendingArticle: String.IsNullOrWhiteSpace(zone.HeaterPart));
                SafetyMotorVertical(elem, new[] { col.ResolvedHeaterPins[0], col.ResolvedHeaterPins[1] },
                    new PointD(conductorXs[0], col.HeaterY));
                ArrangeLeftLabels(elem, -6.0, 4.0);
                int downIdx = SafetyMotorDirectionPins(elem, PinBase.Directions.Down, 2).Single();
                var bot = BlockPin(elem, downIdx);
                double returnY = bot.Y - 8.0;
                BlockCorner(page, bot, new PointD(conductorXs[0], returnY), new PointD(conductorXs[1], returnY));
                BlockCorner(page, new PointD(conductorXs[0], returnY), new PointD(conductorXs[1], returnY),
                    new PointD(conductorXs[1], col.CableY));
                result.Functions.Add(elem);
            }

            // Bond protective earth conductor to a native upward PE chassis pin on the heater (main=false, same DT) so the PE core never floats.
            if (zone.IncludePe)
            {
                double peX = conductorXs[col.LiveConductorCount];
                SafetyBoxPin(page, result, zone.HeaterTag, "PE", new PointD(peX, col.HeaterY), true);
            }
        }

        private static void RouteHeatingCtSecondaryToTerminal(Page page, PointD secPinPt, PointD termBottomPt, double tierY)
        {
            if (Math.Abs(secPinPt.X - termBottomPt.X) <= 0.01)
                return;
            if (Math.Abs(secPinPt.Y - tierY) <= 0.01)
            {
                AddCorner(page, new PointD(termBottomPt.X, tierY), secPinPt.X > termBottomPt.X, true);
                return;
            }
            BlockCorner(page, secPinPt, new PointD(secPinPt.X, tierY), new PointD(termBottomPt.X, tierY));
            BlockCorner(page, new PointD(secPinPt.X, tierY), new PointD(termBottomPt.X, tierY), termBottomPt);
        }

        private static List<Terminal> PlaceHeatingTempSensor(Page page, CircuitBlockResult result,
            EplanApiToolkit.CableCoreMap coreMap, HeatingZoneSpec zone, HeatingColumnPlan col,
            double sensorX, double grid)
        {
            var placedTerminals = new List<Terminal>();
            if (zone.TempSensorKind == TempSensorKind.None) return placedTerminals;

            int wireCount = TempSensorConductorCount(zone.TempSensorKind);
            double pitch = 4.0;
            var xs = new double[wireCount];
            for (int i = 0; i < wireCount; i++) xs[i] = sensorX + i * pitch;

            double ipY = col.SensorTerminalY + 20.0;
            for (int i = 0; i < wireCount; i++)
            {
                SafetyMotorReference(page, result, "sensor." + zone.ZoneId + "." + i,
                    zone.TempSensorNets[i], new PointD(xs[i], ipY), true, false);
                var term = AddTerminal(page, zone.TempSensorStripTag, zone.TempSensorTerminals[i],
                    new PointD(xs[i], col.SensorTerminalY), TerminalKind.FeedThrough);
                int up = SafetyMotorDirectionPins(term, PinBase.Directions.Up, 2).Single();
                SafetyMotorAlign(term, up, new PointD(xs[i], col.SensorTerminalY));
                result.Terminals.Add(term);
                placedTerminals.Add(term);
            }

            if (!String.IsNullOrWhiteSpace(zone.TempSensorCableTag))
            {
                double sensorCableY = PlannerSnapNearest((col.SensorTerminalY + col.SensorElementY) / 2.0, grid);
                string cType = String.IsNullOrWhiteSpace(zone.TempSensorCableType)
                    ? (zone.TempSensorKind == TempSensorKind.Pt100ThreeWire ? "RVVP 3x0.75mm²" : "KX 2x1.0mm²")
                    : zone.TempSensorCableType;
                var sensorCrossings = new List<CableCoreCrossing>();
                for (int i = 0; i < wireCount; i++)
                    sensorCrossings.Add(new CableCoreCrossing(new PointD(xs[i], sensorCableY), (i + 1).ToString(CultureInfo.InvariantCulture)));
                var cable = AddCableWithCores(page, new CableCrossingSpec
                {
                    FullTag = zone.TempSensorCableTag,
                    Start = new PointD(xs[0] - 2.0, sensorCableY),
                    End = new PointD(xs[wireCount - 1] + 2.0, sensorCableY),
                    IsMain = true,
                    CableType = cType,
                    WireCount = wireCount,
                    Description = col.ZoneName + " 测温电缆",
                    Crossings = sensorCrossings,
                    CoreMap = coreMap
                });
                result.Cables.Add(cable);
            }

            string sensorDesc = String.IsNullOrWhiteSpace(zone.TempSensorDescription)
                ? (zone.TempSensorKind == TempSensorKind.Pt100ThreeWire ? "PT100 三线测温" : "热电偶测温")
                : zone.TempSensorDescription;
            string[] defaultFallbacks = zone.TempSensorKind == TempSensorKind.Pt100ThreeWire
                ? new[] { "RT", "BT", "BTH", "R1", "R" }
                : new[] { "BT", "BTH", "TC", "R1", "R" };
            var sensorVariant = ResolveNativeIecVariant(page, zone.TempSensorSymbol, 0, defaultFallbacks, 2, true);
            string[] sensorPins = (zone.TempSensorPins != null && zone.TempSensorPins.Length >= 2)
                ? new[] { zone.TempSensorPins[0], zone.TempSensorPins[1] }
                : (zone.TempSensorKind == TempSensorKind.Pt100ThreeWire ? new[] { "A", "B" } : new[] { "+", "-" });

            var sensor = PlaceDevice(page, zone.TempSensorTag, "IEC_symbol", sensorVariant.SymbolName, sensorVariant.VariantNr,
                new PointD(xs[0], col.SensorElementY), sensorDesc, zone.TempSensorPart, sensorPins, true,
                pendingArticle: String.IsNullOrWhiteSpace(zone.TempSensorPart));
            SafetyMotorVertical(sensor, sensorPins, new PointD(xs[0], col.SensorElementY));
            int sDown = SafetyMotorDirectionPins(sensor, PinBase.Directions.Down, 2).Single();
            var sensorBot = BlockPin(sensor, sDown);
            double retY = sensorBot.Y - 8.0;

            if (zone.TempSensorKind == TempSensorKind.Pt100ThreeWire)
            {
                // 3-wire PT100 compensation loop: B and b join cleanly at the sensor bottom end.
                BlockCorner(page, sensorBot, new PointD(xs[0], retY), new PointD(xs[1], retY));
                AddTee(page, new PointD(xs[1], retY), TeeStem.Up);
                BlockCorner(page, new PointD(xs[1], retY), new PointD(xs[2], retY), new PointD(xs[2], col.SensorTerminalY));
            }
            else
            {
                BlockCorner(page, sensorBot, new PointD(xs[0], retY), new PointD(xs[1], retY));
                BlockCorner(page, new PointD(xs[0], retY), new PointD(xs[1], retY), new PointD(xs[1], col.SensorTerminalY));
            }
            result.Functions.Add(sensor);
            return placedTerminals;
        }

        public static HeatingZoneBuildResult BuildHeatingZonePages(Project project, HeatingZoneBatchConfig config)
        {
            return BuildHeatingZonePages(project, config, null);
        }

        /// <summary>
        /// Automatically builds paginated multi-zone heating circuits (1–24+ zones, 4–6 columns/page via AutoColumns),
        /// supporting 1P/2P/3P heating, SSR / Contactor / Thyristor switching, optional FU fuse, optional TA current
        /// transformer, optional PT100 (3-wire) / Thermocouple (2-wire) with dedicated terminals and paired interruption
        /// points, output terminals, high-temperature CABDL cable, and native IEC heating resistor loads (HE/JR).
        /// </summary>
        public static HeatingZoneBuildResult BuildHeatingZonePages(Project project, HeatingZoneBatchConfig config,
            EplanApiToolkit.CableCoreMap coreMap)
        {
            if (project == null) throw new ArgumentNullException("project");
            var plan = PlanHeatingZonePagination(config);
            var resolvedCoreMap = coreMap ?? new EplanApiToolkit.CableCoreMap();
            var buildResult = new HeatingZoneBuildResult { Plan = plan, CoreMap = resolvedCoreMap };
            var ctTerminalCounters = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var pagePlan in plan.Pages)
            {
                var page = CreatePage(project, config.Plant, config.CabinetLocation, pagePlan.PageCounter,
                    pagePlan.PageTitle, DocumentTypeManager.DocumentType.Circuit, config.PlotFrame, 1);
                buildResult.Pages.Add(page);

                var pageStrips = new Dictionary<string, List<Terminal>>(StringComparer.OrdinalIgnoreCase);
                var pageStripDescs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                Action<string, Terminal, string> recordStripTerminal = delegate(string stripTag, Terminal term, string stripDesc)
                {
                    if (String.IsNullOrWhiteSpace(stripTag) || term == null) return;
                    List<Terminal> list;
                    if (!pageStrips.TryGetValue(stripTag, out list))
                    {
                        list = new List<Terminal>();
                        pageStrips[stripTag] = list;
                        pageStripDescs[stripTag] = stripDesc;
                    }
                    list.Add(term);
                };

                foreach (var col in pagePlan.Columns)
                {
                    var zone = config.Zones[col.ZoneIndex];
                    var result = new CircuitBlockResult();

                    int liveCount = col.LiveConductorCount;
                    int poles = HeatingProtectedPoleCount(zone.PhaseMode);
                    int totalCond = col.TotalConductorCount;
                    double leftClearMm = col.ColumnIndexOnPage == 0
                        ? Math.Max(12.0, col.ColumnX - 6.0 - config.AreaLeft - 1.0)
                        : Math.Max(14.0, pagePlan.ColumnPitchMm - 36.0);

                    // Column header banner (fitted/wrapped so long zone names never clip left/right frame).
                    string header = col.ZoneName + (zone.PowerKw > 0
                        ? String.Format(CultureInfo.InvariantCulture, " ({0:0.##} kW)", zone.PowerKw)
                        : "");
                    double headerX = Math.Max(config.AreaLeft + 2.0, col.ColumnX - 4.0);
                    double headerMaxW = Math.Max(18.0, Math.Min(pagePlan.ColumnPitchMm - 4.0, config.AreaRight - headerX - 2.0));
                    string fittedHeader = EstimateTextWidthMm(header, 1.8) > headerMaxW
                        ? WrapTextToWidth(header, headerMaxW, 1.55, 2) : header;
                    double headerH = FitTextHeightMm(fittedHeader, headerMaxW, 1.8, 1.2);
                    AddZoneLabel(page, fittedHeader, new PointD(headerX, config.AreaTop - 2.0), headerH);

                    // 1. Optional upstream circuit breaker QF placed FIRST so conductorXs match actual native breaker pole X
                    //    (critical for FA2 16 mm 2P pole spacing so pole 2 NEVER shorts into the PE lane!).
                    var conductorXs = new double[totalCond];
                    if (col.HasBreaker)
                    {
                        var breakerPins = DefaultPolePins(poles, zone.BreakerPins);
                        string brkDesc = WrapHeatingLeftDesc(col.ZoneName + " 加热保护", leftClearMm);
                        var breaker = AddBreaker(page, zone.BreakerTag, new PointD(col.ColumnX, col.BreakerY), poles,
                            zone.BreakerPart, brkDesc, breakerPins,
                            pendingArticle: String.IsNullOrWhiteSpace(zone.BreakerPart));
                        int[] bIn, bOut;
                        NamePowerBreakerPoles(breaker, poles, breakerPins, out bIn, out bOut);
                        SafetyMotorAlign(breaker, bIn[0], new PointD(col.ColumnX, col.BreakerY));
                        for (int p = 0; p < poles; p++)
                            conductorXs[p] = BlockPin(breaker, bIn[p]).X;
                        ArrangeLeftLabels(breaker, conductorXs[0] - breaker.Location.X - 6.0, 4.0);
                        result.Functions.Add(breaker);
                    }
                    else
                    {
                        for (int p = 0; p < poles; p++)
                            conductorXs[p] = col.ColumnX + p * 8.0;
                    }
                    for (int i = poles; i < totalCond; i++)
                        conductorXs[i] = PlannerSnapUp(conductorXs[i - 1] + 8.0, config.GridMm);
                    var poleXs = conductorXs.Take(poles).ToArray();

                    // 2. Incoming supply interruption points aligned directly to resolved conductorXs.
                    for (int i = 0; i < totalCond; i++)
                    {
                        double y = (zone.IncludePe && i == liveCount)
                            ? col.IncomingY
                            : (col.IncomingY - 4.0 * i);
                        SafetyMotorReference(page, result, "in." + col.ResolvedIncomingNets[i],
                            col.ResolvedIncomingNets[i], new PointD(conductorXs[i], y), true, false);
                    }

                    // 3. Optional fuse protection FU.
                    if (col.HasFuse)
                    {
                        var fusePins = DefaultPolePins(poles, zone.FusePins);
                        string[] multiFuse = poles == 3 ? new[] { "F3" } : (poles == 2 ? new[] { "F2" } : new string[0]);
                        AlignMultiPoleOrSeriesPoles(page, result, zone.FuseTag, zone.FusePart,
                            WrapHeatingLeftDesc(col.ZoneName + " 熔断器", leftClearMm),
                            multiFuse, new[] { "F1", "F", "FU1" }, poles, poleXs, col.FuseY, fusePins, true);
                    }

                    // 4. Power switching element (SSR / Contactor / ThyristorController).
                    var switchPowerPins = DefaultPolePins(poles, zone.SwitchPowerPins);
                    var switchCtrlPins = DefaultControlPins(zone.SwitchKind, zone.SwitchControlPins);
                    double ctrlX = Math.Max(col.SensorX, PlannerSnapUp(conductorXs[totalCond - 1] + 12.0, config.GridMm));

                    if (zone.SwitchKind == HeatingSwitchKind.ThyristorController)
                    {
                        double boxLeft = poleXs[0] - 4.0;
                        double boxRight = Math.Max(poleXs[poles - 1] + 4.0, ctrlX + 12.0);
                        string rawSwDesc = String.IsNullOrWhiteSpace(zone.SwitchDescription) ? (col.ZoneName + " 调功器") : zone.SwitchDescription;
                        string swDesc = WrapHeatingLeftDesc(rawSwDesc, leftClearMm);
                        var box = AddDeviceBox(page, zone.SwitchTag, new PointD(boxLeft, col.SwitchY - 12.0),
                            new PointD(boxRight, col.SwitchY + 12.0), swDesc, zone.SwitchPart);
                        if (String.IsNullOrWhiteSpace(zone.SwitchPart))
                            MarkPending(box, rawSwDesc, new PointD(2.0, -5.0));
                        ArrangeLeftLabels(box, boxLeft - box.Location.X - 5.0, 4.0);
                        result.Functions.Add(box);

                        for (int p = 0; p < poles; p++)
                        {
                            SafetyBoxPin(page, result, zone.SwitchTag, switchPowerPins[2 * p], new PointD(poleXs[p], col.SwitchY + 12.0), true);
                            SafetyBoxPin(page, result, zone.SwitchTag, switchPowerPins[2 * p + 1], new PointD(poleXs[p], col.SwitchY - 12.0), false);
                        }
                        SafetyBoxPin(page, result, zone.SwitchTag, switchCtrlPins[0], new PointD(ctrlX, col.SwitchY + 12.0), true);
                        SafetyBoxPin(page, result, zone.SwitchTag, switchCtrlPins[1], new PointD(ctrlX + 8.0, col.SwitchY + 12.0), true);
                        SafetyMotorReference(page, result, "ctrl.cmd", zone.ControlCommandNet, new PointD(ctrlX, col.SwitchY + 24.0), true, false);
                        SafetyMotorReference(page, result, "ctrl.com", zone.ControlCommonNet, new PointD(ctrlX + 8.0, col.SwitchY + 24.0), true, false);
                        if (zone.ThyristorAuxSupplyNets != null && zone.ThyristorAuxSupplyNets.Length == 2)
                        {
                            string[] auxPins = (zone.ThyristorAuxSupplyPins != null && zone.ThyristorAuxSupplyPins.Length == 2)
                                ? zone.ThyristorAuxSupplyPins
                                : new[] { "Us+", "Us-" };
                            SafetyBoxPin(page, result, zone.SwitchTag, auxPins[0], new PointD(ctrlX, col.SwitchY - 12.0), false);
                            SafetyBoxPin(page, result, zone.SwitchTag, auxPins[1], new PointD(ctrlX + 8.0, col.SwitchY - 12.0), false);
                            SafetyMotorReference(page, result, "thyristor.aux.0", zone.ThyristorAuxSupplyNets[0], new PointD(ctrlX, col.SwitchY - 24.0), false, false);
                            SafetyMotorReference(page, result, "thyristor.aux.1", zone.ThyristorAuxSupplyNets[1], new PointD(ctrlX + 8.0, col.SwitchY - 24.0), false, false);
                        }
                    }
                    else
                    {
                        string rawSwDesc = String.IsNullOrWhiteSpace(zone.SwitchDescription)
                            ? (zone.SwitchKind == HeatingSwitchKind.SolidStateRelay ? col.ZoneName + " 固态继电器 SSR" : col.ZoneName + " 加热接触器")
                            : zone.SwitchDescription;
                        string swDesc = WrapHeatingLeftDesc(rawSwDesc, leftClearMm);
                        string[] multiContact = poles == 3 ? new[] { "SL3" } : (poles == 2 ? new[] { "SL2" } : new string[0]);
                        AlignMultiPoleOrSeriesPoles(page, result, zone.SwitchTag, null,
                            WrapHeatingLeftDesc(zone.SwitchKind == HeatingSwitchKind.SolidStateRelay ? "SSR 功率输出" : "接触器主触点", leftClearMm),
                            multiContact, new[] { "S", "SL1" }, poles, poleXs, col.SwitchY, switchPowerPins, false);

                        var coilPos = new PointD(ctrlX, col.SwitchY);
                        var coil = AddCoil(page, zone.SwitchTag, coilPos, swDesc, zone.SwitchPart);
                        if (String.IsNullOrWhiteSpace(zone.SwitchPart)) MarkPending(coil, rawSwDesc, new PointD(4.0, -4.0));
                        SafetyMotorVertical(coil, switchCtrlPins, coilPos);
                        result.Functions.Add(coil);
                        SafetyMotorReference(page, result, "ctrl.cmd", zone.ControlCommandNet, new PointD(ctrlX, col.SwitchY + 16.0), true, false);
                        SafetyMotorReference(page, result, "ctrl.com", zone.ControlCommonNet, new PointD(ctrlX, col.SwitchY - 16.0), false, false);
                    }

                    // 5. Optional Current Transformer TA + orthogonally wired secondary terminals on a dedicated offset X lane
                    //    strictly separated from Thyristor aux / SSR coil / TempSensor vertical IPs.
                    double maxZoneRightX = col.HasTempSensor
                        ? (ctrlX + TempSensorConductorCount(zone.TempSensorKind) * 4.0)
                        : (zone.SwitchKind == HeatingSwitchKind.ThyristorController ? (ctrlX + 8.0) : ctrlX);
                    if (col.HasCurrentTransformer)
                    {
                        var ctVariant = ResolveNativeIecVariant(page, zone.CurrentTransformerSymbol, 0,
                            new[] { "LSW1", "W1", "TA1", "WTRAN", "R1" }, 2, true);
                        var ct = PlaceDevice(page, zone.CurrentTransformerTag, "IEC_symbol", ctVariant.SymbolName, ctVariant.VariantNr,
                            new PointD(conductorXs[0], col.CurrentTransformerY),
                            WrapHeatingLeftDesc(col.ZoneName + " 电流互感器", leftClearMm),
                            zone.CurrentTransformerPart, main: true,
                            pendingArticle: String.IsNullOrWhiteSpace(zone.CurrentTransformerPart));
                        int[] ctUp = SafetyMotorDirectionPins(ct, PinBase.Directions.Up, ct.Pins.Length);
                        int[] ctDown = SafetyMotorDirectionPins(ct, PinBase.Directions.Down, ct.Pins.Length);
                        if (ctUp.Length >= 1)
                            SafetyMotorAlign(ct, ctUp[0], new PointD(conductorXs[0], col.CurrentTransformerY));
                        ArrangeLeftLabels(ct, conductorXs[0] - ct.Location.X - 6.0, 4.0);
                        result.Functions.Add(ct);

                        string ctStrip = zone.CurrentTransformerStripTag;
                        if (String.IsNullOrWhiteSpace(ctStrip)) ctStrip = config.DefaultMeasurementStripTag;
                        if (String.IsNullOrWhiteSpace(ctStrip))
                            ctStrip = "=" + config.Plant + "+" + config.CabinetLocation + "-" + pagePlan.PageCounter + "XT_TA";
                        string[] ctTerms = (zone.CurrentTransformerTerminals != null && zone.CurrentTransformerTerminals.Length == 2)
                            ? zone.CurrentTransformerTerminals
                            : AllocateSequentialTerminals(ctStrip, 2, ctTerminalCounters);

                        // Dedicated offset X lanes strictly right of switch coil / thyristor aux / temp sensor.
                        double ctBaseX = PlannerSnapUp(
                            Math.Max(zone.SwitchKind == HeatingSwitchKind.ThyristorController ? (ctrlX + 12.0) : (ctrlX + 8.0),
                                     col.HasTempSensor ? (ctrlX + TempSensorConductorCount(zone.TempSensorKind) * 4.0 + 4.0) : (ctrlX + 8.0)),
                            config.GridMm);
                        var ctTermXs = new[] { ctBaseX, ctBaseX + 4.0 };
                        var ctTermBottoms = new PointD[2];
                        for (int s = 0; s < 2; s++)
                        {
                            double tx = ctTermXs[s];
                            var term = AddTerminal(page, ctStrip, ctTerms[s], new PointD(tx, col.CurrentTransformerY), TerminalKind.FeedThrough);
                            int up = SafetyMotorDirectionPins(term, PinBase.Directions.Up, 2).Single();
                            int down = SafetyMotorDirectionPins(term, PinBase.Directions.Down, 2).Single();
                            SafetyMotorAlign(term, up, new PointD(tx, col.CurrentTransformerY));
                            ctTermBottoms[s] = BlockPin(term, down);
                            result.Terminals.Add(term);
                            recordStripTerminal(ctStrip, term, "电流监测端子排");
                            SafetyMotorReference(page, result, "ct." + s, zone.CurrentTransformerNets[s],
                                new PointD(tx, col.CurrentTransformerY + 12.0), true, false);
                        }

                        // Orthogonally wire CT secondaries (S1/S2) to CT terminal bottom pins.
                        if (ct.Pins.Length >= 4 && ctUp.Length >= 1 && ctDown.Length >= 1)
                        {
                            int priUp = ctUp[0];
                            int priDown = ctDown[0];
                            var secIndices = Enumerable.Range(0, ct.Pins.Length)
                                .Where(idx => idx != priUp && idx != priDown)
                                .OrderBy(idx => BlockPin(ct, idx).X)
                                .Take(2)
                                .ToArray();
                            if (secIndices.Length == 2)
                            {
                                ct.Properties.FUNC_CONNECTIONDESIGNATION[secIndices[0] + 1] = zone.CurrentTransformerSecondaryPins[0];
                                ct.Properties.FUNC_CONNECTIONDESIGNATION[secIndices[1] + 1] = zone.CurrentTransformerSecondaryPins[1];
                                double tier0Y = PlannerSnapDown(Math.Min(ctTermBottoms[0].Y, BlockPin(ct, secIndices[0]).Y) - 4.0, config.GridMm);
                                double tier1Y = tier0Y - 4.0;
                                RouteHeatingCtSecondaryToTerminal(page, BlockPin(ct, secIndices[0]), ctTermBottoms[0], tier0Y);
                                RouteHeatingCtSecondaryToTerminal(page, BlockPin(ct, secIndices[1]), ctTermBottoms[1], tier1Y);
                            }
                        }
                        else
                        {
                            // 2-pin primary inline symbol: place linked secondary winding element (same DT, main=false)
                            // on ctTermXs[0] and wire S1 straight up to ctTerm[0], S2 orthogonally around to ctTerm[1].
                            var secVariant = ResolveNativeIecVariant(page, null, 0, new[] { "W1", "L1", "L", "R1" }, 2, true);
                            double secTopY = PlannerSnapDown(ctTermBottoms[0].Y - 4.0, config.GridMm);
                            var secElem = PlaceDevice(page, zone.CurrentTransformerTag, "IEC_symbol", secVariant.SymbolName, secVariant.VariantNr,
                                new PointD(ctTermXs[0], secTopY), null, null, zone.CurrentTransformerSecondaryPins, false);
                            SafetyMotorVertical(secElem, zone.CurrentTransformerSecondaryPins, new PointD(ctTermXs[0], secTopY));
                            int secDownIdx = SafetyMotorDirectionPins(secElem, PinBase.Directions.Down, 2).Single();
                            var secBot = BlockPin(secElem, secDownIdx);
                            double secRetY = PlannerSnapDown(secBot.Y - 4.0, config.GridMm);
                            BlockCorner(page, secBot, new PointD(ctTermXs[0], secRetY), new PointD(ctTermXs[1], secRetY));
                            BlockCorner(page, new PointD(ctTermXs[0], secRetY), new PointD(ctTermXs[1], secRetY), ctTermBottoms[1]);
                            result.Functions.Add(secElem);
                        }
                        maxZoneRightX = Math.Max(maxZoneRightX, ctTermXs[1] + 4.0);
                    }

                    // 6. Output Terminal Strip XT (FeedThrough for live/N, native ProtectiveEarth for PE).
                    for (int i = 0; i < totalCond; i++)
                    {
                        bool isPe = zone.IncludePe && i == liveCount;
                        var term = AddTerminal(page, zone.OutputStripTag, zone.OutputTerminals[i],
                            new PointD(conductorXs[i], col.OutputTerminalY),
                            isPe ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough);
                        int up = SafetyMotorDirectionPins(term, PinBase.Directions.Up, 2).Single();
                        SafetyMotorAlign(term, up, new PointD(conductorXs[i], col.OutputTerminalY));
                        result.Terminals.Add(term);
                        recordStripTerminal(zone.OutputStripTag, term, "加热出线端子排");
                        result.Ports["out.xt." + zone.OutputTerminals[i]] = BlockPin(term, up);
                    }

                    // 7. High-temperature cable CABDL across all output conductors via AddCableWithCores.
                    int wireCount = zone.CableWireCount > 0 ? zone.CableWireCount : totalCond;
                    string lengthText = zone.CableLengthMeters.HasValue
                        ? zone.CableLengthMeters.Value.ToString(CultureInfo.InvariantCulture)
                        : null;
                    var powerCrossings = new List<CableCoreCrossing>();
                    for (int i = 0; i < totalCond; i++)
                        powerCrossings.Add(new CableCoreCrossing(new PointD(conductorXs[i], col.CableY), col.ResolvedCableCoreIds[i]));
                    var cable = AddCableWithCores(page, new CableCrossingSpec
                    {
                        FullTag = zone.CableTag,
                        Start = new PointD(conductorXs[0] - 3.0, col.CableY),
                        End = new PointD(conductorXs[totalCond - 1] + 3.0, col.CableY),
                        IsMain = true,
                        CableType = zone.CableType,
                        Length = lengthText,
                        WireCount = wireCount,
                        Description = col.ZoneName + " 高温加热电缆",
                        PartNumber = zone.CablePart,
                        Crossings = powerCrossings,
                        CoreMap = resolvedCoreMap
                    });
                    result.Cables.Add(cable);

                    // 8. Heating element load HE / JR (native IEC heating resistor symbol, zero blank blackbox).
                    PlaceHeatingLoad(page, result, zone, col, conductorXs, leftClearMm);

                    // 9. Optional temperature sensor (PT100 three-wire or thermocouple two-wire).
                    var sensorTerms = PlaceHeatingTempSensor(page, result, resolvedCoreMap, zone, col, ctrlX, config.GridMm);
                    foreach (var st in sensorTerms)
                        recordStripTerminal(zone.TempSensorStripTag, st, "测温传感器端子排");

                    // 10. Optional field LocationBox around heater + sensor when HeaterLocation differs from cabinet.
                    if (!String.IsNullOrWhiteSpace(zone.HeaterLocation) &&
                        !String.Equals(zone.HeaterLocation.Trim(), config.CabinetLocation.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        double locLeft = Math.Max(config.AreaLeft + 2.0,
                            conductorXs[0] - (zone.PhaseMode == HeatingPhaseMode.ThreePhase3P && zone.ThreePhaseWiring == ThreePhaseHeaterWiring.Delta ? 10.0 : 8.0));
                        double boxRight = col.HasTempSensor
                            ? (ctrlX + TempSensorConductorCount(zone.TempSensorKind) * 4.0 + 4.0)
                            : (conductorXs[totalCond - 1] + 6.0);
                        boxRight = Math.Min(config.AreaRight - 2.0, Math.Max(boxRight, maxZoneRightX));
                        var locBox = AddLocationBox(page, config.Plant, zone.HeaterLocation.Trim(),
                            new PointD(locLeft, col.HeaterY - 22.0),
                            new PointD(boxRight, col.HeaterY + 12.0),
                            col.ZoneName);
                        buildResult.LocationBoxes.Add(locBox);
                    }

                    buildResult.ZoneResults.Add(result);
                }

                // Finalize every terminal strip placed on this page with native TDEF definitions and clean labels.
                foreach (var kvp in pageStrips)
                {
                    if (kvp.Value.Count == 0) continue;
                    string stripDesc;
                    pageStripDescs.TryGetValue(kvp.Key, out stripDesc);
                    FinalizeTerminalStrip(page, kvp.Key, kvp.Value, null, null, null, stripDesc);
                }
            }

            return buildResult;
        }
#endif
    }
}

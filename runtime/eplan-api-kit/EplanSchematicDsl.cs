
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
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    /// <summary>Native drawing helpers. Coordinates are in page model units.</summary>
    public static partial class EplanSchematicDsl
    {
        public enum TeeStem { Down, Right, Up, Left }
        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }
        public enum SensorOutput { Pnp, Npn }
        public const string PendingArticleText = "待核";

        public static Page CreatePage(Project project, string plant, string location, string counter, string title,
            DocumentTypeManager.DocumentType type = DocumentTypeManager.DocumentType.Circuit, string frame = null, double scale = 1)
        {
            if (!(scale > 0) || Double.IsInfinity(scale)) throw new ArgumentOutOfRangeException("scale");
            var properties = new PagePropertyList();
            properties.PAGE_COUNTER = counter;
            if (!String.IsNullOrWhiteSpace(plant)) properties.DESIGNATION_PLANT = plant;
            if (!String.IsNullOrWhiteSpace(location)) properties.DESIGNATION_LOCATION = location;
            var page = new Page();
            page.Create(project, type, properties);
            if (!String.IsNullOrWhiteSpace(title)) page.Properties.PAGE_NOMINATIOMN = Localized(FormatPageTitle(title));
            if (!String.IsNullOrWhiteSpace(frame)) page.Properties.PAGE_FORMPLOT = Path.GetFileNameWithoutExtension(frame);
            page.Properties.PAGE_SCALE = scale;
            return page;
        }

        public static Function PlaceDevice(Page page, string fullTag, string library, string symbol, int variant,
            PointD origin, string description = null, string partNumber = null, string[] pins = null,
            bool main = true, string articleVariant = "1", bool pendingArticle = false)
        {
            var definition = Variant(page, library, symbol, variant);
            if (pins != null && (pins.Length != definition.ConnectionPoints.Length || pins.Any(String.IsNullOrWhiteSpace)))
                throw new ArgumentException("Supply one designation for every native symbol pin.", "pins");
            var function = (Function)SymbolReference.Create(definition, page);
            function.Location = origin;
            function.Name = fullTag;
            function.IsMainFunction = main;
            if (description != null) function.Properties.FUNC_TEXT = Localized(description);
            if (pins != null)
            {
                for (int i = 0; i < pins.Length; i++)
                    function.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = pins[i];
                ShowPins(function);
            }
            if (main && !String.IsNullOrWhiteSpace(partNumber))
            {
                try { function.AddArticleReference(partNumber, articleVariant, 1); }
                catch (CannotAddArticleException)
                {
                    // A newly placed symbol may not have an article-reference record until the builder commits.
                    // EPLAN materializes the indexed article properties when it saves the function.
                    string current = function.Properties.FUNC_ARTICLE_PARTNR[1].IsEmpty ? "" : (string)function.Properties.FUNC_ARTICLE_PARTNR[1];
                    if ((!String.IsNullOrWhiteSpace(current) &&
                         !String.Equals(current, partNumber, StringComparison.OrdinalIgnoreCase)) ||
                        !EplanProjectCli.SafeProjectArticles(page.Project).Any(article =>
                            String.Equals(article.PartNr, partNumber, StringComparison.OrdinalIgnoreCase) &&
                            String.Equals(article.VariantNr, articleVariant, StringComparison.OrdinalIgnoreCase)))
                        throw;
                    function.Properties.FUNC_ARTICLE_PARTNR[1] = partNumber;
                    function.Properties.FUNC_ARTICLE_VARIANT[1] = articleVariant;
                    function.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                }
                ShowArticlePartNr(function, new PointD(6, -4));
            }
            else if (main && pendingArticle)
                MarkPending(function, description, new PointD(6, -4));
            return function;
        }

        public static BoxedDevice AddDeviceBox(Page page, string fullTag, PointD bottomLeft, PointD topRight,
            string description = null, string partNumber = null, string articleVariant = "1")
        {
            var box = new BoxedDevice();
            box.Create(page, Variant(page, "SPECIAL", "DC", 0), bottomLeft, topRight);
            box.Name = fullTag;
            box.IsMainFunction = true;
            if (description != null)
                box.Properties.FUNC_TEXT = Localized(description);
            if (!String.IsNullOrWhiteSpace(partNumber))
            {
                BindArticleReferenceSafe(box, partNumber, articleVariant);
                ShowArticlePartNr(box, new PointD(6, -4));
            }
            return box;
        }

        internal static void BindArticleReferenceSafe(Function function, string partNumber, string articleVariant = "1")
        {
            if (function == null || String.IsNullOrWhiteSpace(partNumber)) return;
            string variant = String.IsNullOrWhiteSpace(articleVariant) ? "1" : articleVariant;
            bool alreadyAttached = function.ArticleReferences != null &&
                function.ArticleReferences.Any(a =>
                    String.Equals(a.PartNr, partNumber, StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(String.IsNullOrWhiteSpace(a.VariantNr) ? "1" : a.VariantNr, variant, StringComparison.OrdinalIgnoreCase));
            if (alreadyAttached) return;
            try
            {
                function.AddArticleReference(partNumber, variant, 1);
            }
            catch (CannotAddArticleException)
            {
                function.Properties.FUNC_ARTICLE_PARTNR[1] = partNumber;
                function.Properties.FUNC_ARTICLE_VARIANT[1] = variant;
                function.Properties.FUNC_ARTICLE_COUNT[1] = 1;
            }
        }

        public static G.PropertyPlacement ShowArticlePartNr(SymbolReference symbol, PointD offset, double height = 1.6,
            G.TextBase.JustificationType justification = G.TextBase.JustificationType.TopLeft)
        {
            AnyPropertyId property = Properties.Function.FUNC_ARTICLE_PARTNR;
            property.Index = 1;
            return ReplaceLabel(symbol, property, offset, height, justification);
        }

        public static void ArrangeLeftLabels(Function function, double left = -4, double top = 4,
            double spacing = 2.8, double height = 1.6)
        {
            // EPLAN may abbreviate the displayed DT to an empty inherited component.
            // Preserve the identifying name while requesting the location-qualified caption.
            string full = function.Name;
            int location = full.IndexOf('+');
            string desired = location >= 0 ? full.Substring(location) : full;
            if (location >= 0 && function.VisibleName != desired)
            {
                function.VisibleName = desired;
                if (function.Name != full) function.Name = full;
                if (function.Name != full) throw new InvalidOperationException("Device tag changed while arranging labels: " + full);
            }
            bool visibleTag = !String.IsNullOrWhiteSpace(function.VisibleName) && function.VisibleName != "=" &&
                (location < 0 || function.VisibleName == desired);
            if (!function.UseLocalPropertyPlacements) function.SwitchLocalPropertyPlacements(true);
            foreach (var old in function.PropertyPlacements.Where(label =>
                IsLeftLabelProperty(label.DisplayedProperty.AsInt)).ToArray())
                old.Remove();

            var align = G.TextBase.JustificationType.TopRight;
            EplanApiToolkit.AppendProperty(function, Property(visibleTag ? 20010 : 20006), new PointD(left, top), height, align);
            AnyPropertyId text = function.Properties.FUNC_TEXT.IsEmpty ?
                Properties.Function.FUNC_TEXT_AUTOMATIC : Properties.Function.FUNC_TEXT;
            EplanApiToolkit.AppendProperty(function, text, new PointD(left, top - spacing), height, align);
            int extraDescLines = 0;
            if (!function.Properties.FUNC_TEXT.IsEmpty)
            {
                string rawDesc = ((object)function.Properties.FUNC_TEXT).ToString() ?? "";
                string[] segments = rawDesc.Split(';');
                for (int s = 0; s < segments.Length; s++)
                {
                    int segNewlines = 0;
                    string seg = segments[s];
                    for (int i = 0; i < seg.Length; i++)
                        if (seg[i] == '\n') segNewlines++;
                    if (segNewlines > extraDescLines) extraDescLines = segNewlines;
                }
                if (extraDescLines > 4) extraDescLines = 4;
            }
            double partOffset = extraDescLines > 0
                ? spacing + (extraDescLines + 1) * Math.Max(spacing, height * 1.9)
                : 2 * spacing;
            if (function.ArticleReferences.Length != 0 || !function.Properties.FUNC_ARTICLE_PARTNR[1].IsEmpty)
                ShowArticlePartNr(function, new PointD(left, top - partOffset), height, align);
        }

        private static bool IsLeftLabelProperty(int id)
        {
            // The visible / identifying DT, DT components, manual / automatic function
            // text and indexed article fields compete for the same three positions.
            return id == 20005 || id == 20006 || id == 20009 || id == 20010 || id == 20012 ||
                id == 20011 || id == 20031 || id == 20100 || id == 20101 || id == 20106;
        }

        public static void ShowPins(Function function, double offsetX = -2, double height = 1.6)
        {
            if (!function.UseLocalPropertyPlacements) function.SwitchLocalPropertyPlacements(true);
            foreach (var label in function.PropertyPlacements.Where(item => item.DisplayedProperty.AsInt == 20022).ToArray())
                label.Remove();
            for (short index = 1; index <= function.Pins.Length; index++)
            {
                PointD pin = function.Pins[index - 1].Location;
                double offsetY = pin.Y >= 0 ? .5 : -.5;
                var property = Property(20022);
                property.Index = index;
                EplanApiToolkit.AppendProperty(function, property, new PointD(pin.X + offsetX, pin.Y + offsetY),
                    height, pin.Y >= 0 ? G.TextBase.JustificationType.BottomRight : G.TextBase.JustificationType.TopRight);
            }
        }

        public static Function AddBreaker(Page page, string fullTag, PointD origin, int poles,
            string partNumber = null, string description = null, string[] pins = null, int variant = 0,
            string articleVariant = "1", bool pendingArticle = false)
        {
            if (poles < 1 || poles > 4) throw new ArgumentOutOfRangeException("poles");
            string symbol = "FA" + poles.ToString(CultureInfo.InvariantCulture);
            return PlaceDevice(page, fullTag, "IEC_symbol", symbol, variant, origin, description, partNumber,
                pins ?? Enumerable.Range(1, 2 * poles).Select(pin => pin.ToString(CultureInfo.InvariantCulture)).ToArray(),
                true, articleVariant, pendingArticle);
        }

        public static Function AddMotor3Phase(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "M3_1", variant, origin, description, partNumber,
                new[] { "U", "V", "W", "PE" }, true, articleVariant);
        }

        public static Function AddSolenoidValve(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "Y1", variant, origin, description, partNumber,
                new[] { "1", "2" }, true, articleVariant);
        }

        public static Function AddCoil(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "K", variant, origin, description, partNumber,
                new[] { "A1", "A2" }, true, articleVariant);
        }

        /// <summary>Places an auxiliary contact under the same full tag as its coil.</summary>
        public static Function AddContactNO(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "S", variant, origin, description,
                pins: pins ?? new[] { "13", "14" }, main: false);
        }

        /// <summary>Places an auxiliary contact under the same full tag as its coil.</summary>
        public static Function AddContactNC(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "O", variant, origin, description,
                pins: pins ?? new[] { "21", "22" }, main: false);
        }

        public static Function AddPushButton(Page page, string fullTag, PointD origin, bool normallyClosed = false,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", normallyClosed ? "SOD" : "SSD", variant, origin,
                description, partNumber, pins ?? (normallyClosed ? new[] { "21", "22" } : new[] { "13", "14" }),
                true, articleVariant);
        }

        public static Function AddEmergencyStop(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            bool main = true, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "SONOT2", variant, origin, description, partNumber,
                pins ?? new[] { "11", "12" }, main, articleVariant);
        }

        public static Function AddPilotLamp(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            bool main = true, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "H", variant, origin, description, partNumber,
                pins ?? new[] { "X1", "X2" }, main, articleVariant);
        }

        /// <summary>Uses a native three-wire solid-state sensor. The function text specifies the output and sensing technology.</summary>
        public static Function AddSensor3Wire(Page page, string fullTag, PointD origin,
            SensorOutput output = SensorOutput.Pnp, bool magnetic = false, bool normallyClosed = false,
            string description = null, string partNumber = null, string[] pins = null, int variant = 6,
            string articleVariant = "1")
        {
            if (output != SensorOutput.Pnp && output != SensorOutput.Npn)
                throw new ArgumentOutOfRangeException("output");
            string polarity = output == SensorOutput.Pnp ? "PNP" : "NPN";
            string text;
            if (String.IsNullOrWhiteSpace(description))
            {
                text = (magnetic ? "Magnetic sensor" : "Proximity sensor") + " (" + polarity + ")";
            }
            else
            {
                string trimmedDesc = description.Trim();
                bool hasPolarity = Regex.IsMatch(trimmedDesc,
                    @"(?:^|[^A-Za-z0-9])" + polarity + @"(?:$|[^A-Za-z0-9])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                text = hasPolarity ? trimmedDesc : (trimmedDesc + " (" + polarity + ")");
            }
            var sensor = PlaceDevice(page, fullTag, "IEC_symbol", normallyClosed ? "SOLR" : "SSLR", variant,
                origin, text, partNumber, pins ?? new[] { "1", "4", "3" }, true, articleVariant);
            ReplaceLabel(sensor, Properties.Function.FUNC_TEXT, new PointD(0, -6), 1.6,
                G.TextBase.JustificationType.TopLeft);
            return sensor;
        }

        /// <summary>Draws an IEC-style warning triangle and fits the supplied text into the reserved area.</summary>
        public static G.Rectangle AddWarningBox(Page page, PointD bottomLeft, PointD topRight,
            string text, double textHeight = 2.5)
        {
            RequireArea(bottomLeft, topRight);
            if (!(textHeight > 0) || Double.IsInfinity(textHeight))
                throw new ArgumentOutOfRangeException("textHeight");
            if (String.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Supply the warning text.", "text");

            double width = topRight.X - bottomLeft.X, height = topRight.Y - bottomLeft.Y;
            double triangle = Math.Min(width * .22, height * .65);
            double inset = triangle / 5;
            double textWidth = Math.Max(4.0, width - triangle - 3 * inset);
            string wrapped = WrapTextToWidth(text.Replace("\r\n", "\n").Replace('\r', '\n'), textWidth, Math.Min(textHeight, 2.0), 4);
            string[] lines = wrapped.Split('\n');
            double size = Math.Min(
                FitTextHeightMm(wrapped, textWidth, textHeight, 1.1),
                Math.Max(1.1, (height - 2 * inset) / (1.65 * Math.Max(1, lines.Length))));

            var frame = new G.Rectangle();
            frame.Create(page);
            frame.SetArea(bottomLeft, topRight);
            frame.Pen = new G.Pen(7, 0, 1, .25, frame.Pen.LineEndType);
            double left = bottomLeft.X + inset, baseY = bottomLeft.Y + (height - triangle) / 2;
            var points = new[] { new PointD(left, baseY), new PointD(left + triangle, baseY),
                new PointD(left + triangle / 2, baseY + triangle) };
            for (int i = 0; i < points.Length; i++)
            {
                var line = new G.Line();
                line.Create(page, points[i], points[(i + 1) % points.Length]);
                line.Pen = frame.Pen;
            }
            var mark = AddZoneLabel(page, "!", new PointD(left + triangle / 2, baseY + triangle * .6), triangle * .4);
            mark.Justification = G.TextBase.JustificationType.TopCenter;
            double y = bottomLeft.Y + (height + 1.65 * lines.Length * size) / 2;
            foreach (string line in lines)
            {
                if (line.Length != 0)
                    AddZoneLabel(page, line, new PointD(left + triangle + inset, y), size);
                y -= 1.65 * size;
            }
            return frame;
        }

        public static TerminalStrip AddTerminalStrip(Page page, string fullTag, PointD origin, string description = null)
        {
            var strip = (TerminalStrip)SymbolReference.Create(Variant(page, "SPECIAL", "TDEF", 0), page);
            strip.Name = fullTag;
            strip.Location = origin;
            if (!String.IsNullOrWhiteSpace(description)) strip.Properties.FUNC_TEXT = Localized(description);
            return strip;
        }

        /// <summary>Use the verified catalogue function definition for neutral terminals.</summary>
        public static Terminal AddTerminal(Page page, string stripTag, string designation, PointD origin,
            TerminalKind kind = TerminalKind.FeedThrough, bool isMainTerminal = true, string description = null,
            FunctionDefinition functionDefinition = null, string symbol = null, int variant = 0)
        {
            if (String.IsNullOrWhiteSpace(designation) || designation.Contains(":"))
                throw new ArgumentException("Supply a valid terminal designation.", "designation");
            if (kind == TerminalKind.Neutral && functionDefinition == null)
                throw new ArgumentException("Supply the verified native N-terminal function definition.", "functionDefinition");
            if (functionDefinition != null && functionDefinition.FunctionCategory != Eplan.EplApi.Base.Enums.FunctionCategory.Terminal)
                throw new ArgumentException("The supplied function definition must belong to the Terminal category.", "functionDefinition");
            SymbolVariant resolved;
            if (symbol != null)
                resolved = Variant(page, "IEC_symbol", symbol, variant);
            else if (kind == TerminalKind.ProtectiveEarth)
            {
                try { resolved = Variant(page, "IEC_symbol", "X2_PE", variant); }
                catch (InvalidOperationException) { resolved = Variant(page, "IEC_symbol", "X2_NB", variant); }
                catch (ArgumentException) { resolved = Variant(page, "IEC_symbol", "X2_NB", variant); }
                catch (KeyNotFoundException) { resolved = Variant(page, "IEC_symbol", "X2_NB", variant); }
            }
            else
                resolved = Variant(page, "IEC_symbol", "X2_NB", variant);
            var placed = SymbolReference.Create(resolved, page);
            try
            {
                var terminal = (Terminal)placed;
                if (kind == TerminalKind.ProtectiveEarth)
                {
                    try { ConfigureProtectiveEarthTerminal(terminal, page.Project, functionDefinition); }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException("Cannot create PE terminal " + stripTag + ":" + designation +
                            " using " + resolved.SymbolName + ". " + error.Message, error);
                    }
                }
                else if (functionDefinition != null)
                    terminal.FunctionDefinition = functionDefinition;
                terminal.Location = origin;
                terminal.Name = stripTag + ":" + designation;
                terminal.IsMainTerminal = isMainTerminal;
                if (!String.IsNullOrWhiteSpace(description)) terminal.Properties.FUNC_TEXT = Localized(description);
                return terminal;
            }
            catch
            {
                if (placed != null && placed.IsValid) placed.Remove();
                throw;
            }
        }

        private static void ConfigureProtectiveEarthTerminal(Terminal terminal, Project project, FunctionDefinition requested)
        {
            var category = Eplan.EplApi.Base.Enums.FunctionCategory.Terminal;
            var pe = Eplan.EplApi.Base.Enums.PinPotentialType.PE;
            // The numeric constructor resolves a definition from this project's
            // function-definition library and throws if the entry does not exist.
            bool nativePeSymbol = String.Equals(terminal.SymbolVariant.SymbolName, "X2_PE", StringComparison.OrdinalIgnoreCase);
            var original = terminal.FunctionDefinition;
            // Terminal 100/6/3 bonds both conductors to the mounting rail.
            var expected = requested ?? (nativePeSymbol ? original : new FunctionDefinition(project, category, 6, 3));
            if (expected == null || expected.FunctionCategory != category)
                throw new InvalidOperationException("The selected native PE terminal has no terminal function definition.");
            bool nativeDefinition = nativePeSymbol && original != null && original.FunctionCategory == category &&
                expected.Group == original.Group && expected.Id == original.Id;
            if (!nativeDefinition)
            {
                // Verify the candidate in the project library, not via mutable potentials
                // inherited from the symbol or a previous function definition.
                var definedPins = expected.ConnectionPoints;
                if (definedPins.Length < 2 || definedPins.Any(pin => pin.PinPotential != pe))
                    throw new InvalidOperationException("Alternative terminal definition " + expected.Group + "/" + expected.Id +
                        " does not define protective-earth connection points.");
            }
            if (!nativeDefinition) terminal.FunctionDefinition = expected;
            var actual = terminal.FunctionDefinition;
            if (actual == null || actual.FunctionCategory != category || actual.Group != expected.Group || actual.Id != expected.Id)
                throw new InvalidOperationException("PE function-definition readback failed for Terminal " +
                    expected.Group + "/" + expected.Id + ".");
            var pins = terminal.Pins;
            if (pins.Length < 2)
                throw new InvalidOperationException("A PE feed-through terminal requires two conducting pins.");
            foreach (var pin in pins)
                if (pin.PinPotential != pe) pin.PinPotential = pe;
            var saved = terminal.Pins;
            if (saved.Length != pins.Length || saved.Any(pin => pin.PinPotential != pe))
                throw new InvalidOperationException("Native PE pin-potential readback failed for Terminal " +
                    actual.Group + "/" + actual.Id + ".");
        }

        public static ConnectionDefinitionPoint AddWireNumber(Page page, string designation, PointD origin,
            string color = null, bool visible = true, int variant = 0)
        {
            if (String.IsNullOrWhiteSpace(designation)) throw new ArgumentException("Supply a wire designation.", "designation");
            var point = (ConnectionDefinitionPoint)PlaceSymbol(page, "CDPNG", variant, origin);
            point.Properties.CONNECTION_DESIGNATION = designation;
            color = color ?? StandardWireColor(designation);
            if (!String.IsNullOrWhiteSpace(color)) point.Properties.CONNECTION_WIRENUMBER = color;
            point.SwitchLocalPropertyPlacements(true);
            foreach (var label in point.PropertyPlacements.ToArray()) label.IsVisible = false;
            if (visible)
                ReplaceLabel(point, Property(31011), new PointD(-1, 0), 1.45, G.TextBase.JustificationType.MiddleRight);
            return point;
        }

        internal static string StandardWireColor(string designation)
        {
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?\d*PE$", options)) return "GNYE";
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?N[0-9]*$", options)) return "LBU";
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?(?:24|0)V[0-9]*$", options)) return "BU";
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?[0-9]*L[1-3]$", options)) return "BK";
            return null;
        }

        public static SymbolReference AddCorner(Page page, PointD origin, bool opensRight, bool opensUp)
        {
            return PlaceSymbol(page, "CO", opensRight ? (opensUp ? 1 : 0) : (opensUp ? 2 : 3), origin);
        }

        public static SymbolReference AddTee(Page page, PointD origin, TeeStem stem)
        {
            switch (stem)
            {
                case TeeStem.Down: return AddTee(page, origin, "TLRU", 0);
                case TeeStem.Right: return AddTee(page, origin, "TOUR", 0);
                case TeeStem.Up: return AddTee(page, origin, "TLRO", 0);
                case TeeStem.Left: return AddTee(page, origin, "TOUL", 0);
                default: throw new ArgumentOutOfRangeException("stem");
            }
        }

        public static SymbolReference AddTee(Page page, PointD origin, string verifiedSymbol, int variant)
        { return PlaceSymbol(page, verifiedSymbol, variant, origin); }

        // Directions refer to the arrow. The electrical lead approaches from the opposite side.
        public static InterruptionPoint AddInterruptionUp(Page page, string name, PointD origin, bool isStarSource = false)
        { return AddInterruption(page, name, origin, "BPIN", 1, isStarSource); }

        public static InterruptionPoint AddInterruptionDown(Page page, string name, PointD origin, bool isStarSource = false)
        { return AddInterruption(page, name, origin, "BPIN", 3, isStarSource); }

        public static InterruptionPoint AddInterruptionLeft(Page page, string name, PointD origin, bool isStarSource = false)
        { return AddInterruption(page, name, origin, "BPIN", 2, isStarSource); }

        public static InterruptionPoint AddInterruptionRight(Page page, string name, PointD origin, bool isStarSource = false)
        { return AddInterruption(page, name, origin, "BP", 0, isStarSource); }

        private static InterruptionPoint AddInterruption(Page page, string name, PointD origin, string symbol, int variant,
            bool isStarSource)
        {
            var point = (InterruptionPoint)PlaceSymbol(page, symbol, variant, origin);
            string normalized = String.IsNullOrWhiteSpace(name) ? name : name.Trim();
            if (!String.IsNullOrEmpty(normalized) &&
                !System.Text.RegularExpressions.Regex.IsMatch(normalized, @"^(=[^+=-]*)?(\+[^+-]*)?-"))
            {
                normalized = "=+-" + normalized;
            }
            point.Name = normalized;
            point.IsStarSource = isStarSource;
            if (isStarSource)
            {
                point.Properties.INTERRUPTIONPOINT_SHOWALLCROSSREFERENCES = false;
                point.Properties.INTERRUPTIONPOINT_SHOWALLCROSSREFERENCEDESTINATIONS = false;
            }
            return point;
        }

        public static Cable AddCableDefinition(Page page, string fullTag, PointD start, PointD end, bool main,
            string type = null, string length = null, int wireCount = 0, string description = null,
            string partNumber = null, string articleVariant = "1")
        {
            if (main && (String.IsNullOrWhiteSpace(type) || wireCount < 1))
                throw new ArgumentException("The main cable definition needs a cable type and a positive core count.");
            var cable = new Cable();
            cable.Create(page, Variant(page, "SPECIAL", "CABDL", 0), start, end);
            cable.Name = fullTag;
            cable.IsMainFunction = main;
            if (main)
            {
                cable.Properties.FUNC_CABLETYPE = type;
                cable.Properties.FUNC_CABLEWIRECOUNT = wireCount.ToString(CultureInfo.InvariantCulture);
                if (!String.IsNullOrWhiteSpace(length)) cable.Properties.FUNC_CABLELENGTH = length;
                if (description != null) cable.Properties.FUNC_TEXT = Localized(description);
                if (!String.IsNullOrWhiteSpace(partNumber))
                {
                    BindArticleReferenceSafe(cable, partNumber, articleVariant);
                    if (Math.Abs(end.X - start.X) >= Math.Abs(end.Y - start.Y))
                        ShowArticlePartNr(cable, new PointD(-3.5, -1.2), 1.4, G.TextBase.JustificationType.TopRight);
                    else
                        ShowArticlePartNr(cable, new PointD(6, 2));
                }
            }
            return cable;
        }

        public static Cable AddStrandCable(Page page, string fullTag, double top, double bottom, double trunkX,
            IEnumerable<EplanApiToolkit.Strand> strands, string type, int wireCount, EplanApiToolkit.CableCoreMap cores,
            string partNumber = null, string articleVariant = "1", string length = null, string description = null)
        {
            if (cores == null) throw new ArgumentNullException("cores");
            return EplanApiToolkit.NativeStrandCable(page.Project, page, fullTag, top, bottom, trunkX, strands, type,
                partNumber, articleVariant, length, wireCount, description == null ? null : Localized(description), cores);
        }

        public static LocationBox AddLocationBox(Page page, string plant, string location, PointD bottomLeft, PointD topRight,
            string label = null)
        {
            RequireArea(bottomLeft, topRight);
            var box = new LocationBox();
            box.Create(page, Variant(page, "SPECIAL", "SC", 0));
            box.Location = new PointD(bottomLeft.X, topRight.Y);
            box.SetLogicalArea(bottomLeft, topRight);
            string normalizedPlant = String.IsNullOrWhiteSpace(plant) ? "" : plant.Trim().TrimStart('=');
            string normalizedLocation = String.IsNullOrWhiteSpace(location) ? "" : location.Trim().TrimStart('+');
            box.Name = "=" + normalizedPlant + "+" + normalizedLocation;
            ReplaceLabel(box, Property(20010), new PointD(3, -2), 2.1, G.TextBase.JustificationType.TopLeft);
            if (!String.IsNullOrWhiteSpace(label))
                AddZoneLabel(page, label, new PointD(bottomLeft.X + 3, topRight.Y - 6), 1.8);
            return box;
        }

        public static Function AddPanelPlate(Page page, string fullTag, PointD bottomLeft, PointD topRight, string text = null)
        {
            RequireArea(bottomLeft, topRight);
            var panel = new Function();
            panel.Create(page, Variant(page, "SPECIAL", "PAN", 0), bottomLeft, topRight);
            panel.Name = fullTag;
            if (!String.IsNullOrWhiteSpace(text)) panel.Properties.FUNC_TEXT = Localized(text);
            return panel;
        }

        public static G.Rectangle AddWireDuct(Page page, PointD bottomLeft, PointD topRight, string label = "40×60",
            double labelHeight = 1.6)
        {
            RequireArea(bottomLeft, topRight);
            var body = new G.Rectangle();
            body.Create(page);
            body.SetArea(bottomLeft, topRight);
            body.Pen = new G.Pen(7, 0, 1, .18, body.Pen.LineEndType);
            if (!String.IsNullOrWhiteSpace(label))
                AddZoneLabel(page, label, new PointD(bottomLeft.X + labelHeight, topRight.Y - labelHeight), labelHeight);
            return body;
        }

        public static G.Line AddDinRail(Page page, PointD start, double length)
        {
            RequireArea(start, new PointD(start.X + length, start.Y + 1));
            var rail = new G.Line();
            rail.Create(page, start, new PointD(start.X + length, start.Y));
            rail.Pen = new G.Pen(7, 0, 1, .18, rail.Pen.LineEndType);
            return rail;
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var label = new G.Text();
            label.Create(page, Localized(text), height);
            label.Location = anchor;
            label.Justification = G.TextBase.JustificationType.TopLeft;
            return label;
        }

        internal static void MarkPending(Function function, string description, PointD offset, double height = 1.6)
        {
            function.Properties.FUNC_TEXT = Localized(String.IsNullOrWhiteSpace(description) ?
                PendingArticleText : PendingArticleText + " · " + description);
            ReplaceLabel(function, Properties.Function.FUNC_TEXT, offset, height, G.TextBase.JustificationType.TopLeft);
        }

        internal static bool IsWideCjkChar(char ch)
        {
            return (ch >= 0x2E80 && ch <= 0x9FFF) ||
                (ch >= 0xF900 && ch <= 0xFAFF) ||
                (ch >= 0xFE30 && ch <= 0xFE6F) ||
                (ch >= 0xFF00 && ch <= 0xFF60) ||
                (ch >= 0xFFE0 && ch <= 0xFFE6) ||
                (ch >= 0xAC00 && ch <= 0xD7AF);
        }

        internal static double EstimateTextWidthMm(string text, double heightMm)
        {
            if (String.IsNullOrEmpty(text) || !(heightMm > 0) || Double.IsInfinity(heightMm))
                return 0.0;
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            double maxWidth = 0.0;
            double current = 0.0;
            for (int i = 0; i < normalized.Length; i++)
            {
                char ch = normalized[i];
                if (ch == '\n')
                {
                    if (current > maxWidth) maxWidth = current;
                    current = 0.0;
                }
                else
                {
                    current += IsWideCjkChar(ch) ? (1.45 * heightMm) : (0.78 * heightMm);
                }
            }
            if (current > maxWidth) maxWidth = current;
            return maxWidth;
        }

        internal static string WrapTextToWidth(string text, double maxWidthMm, double heightMm, int maxLines = 3)
        {
            if (String.IsNullOrWhiteSpace(text)) return text ?? "";
            if (!(maxWidthMm > 0) || Double.IsInfinity(maxWidthMm) || !(heightMm > 0) || Double.IsInfinity(heightMm))
                return text;
            if (maxLines < 1) maxLines = 1;
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (EstimateTextWidthMm(normalized, heightMm) <= maxWidthMm)
                return text;

            var outputLines = new List<string>();
            string[] paragraphs = normalized.Split('\n');
            for (int p = 0; p < paragraphs.Length; p++)
            {
                string para = paragraphs[p].Trim();
                if (para.Length == 0)
                {
                    outputLines.Add("");
                    continue;
                }
                if (EstimateTextWidthMm(para, heightMm) <= maxWidthMm)
                {
                    outputLines.Add(para);
                    continue;
                }

                // Tokenize into CJK single-char units, ASCII words, and whitespace separators.
                var tokens = new List<string>();
                int idx = 0;
                while (idx < para.Length)
                {
                    char ch = para[idx];
                    if (Char.IsWhiteSpace(ch))
                    {
                        while (idx < para.Length && Char.IsWhiteSpace(para[idx])) idx++;
                        tokens.Add(" ");
                    }
                    else if (IsWideCjkChar(ch))
                    {
                        tokens.Add(ch.ToString());
                        idx++;
                    }
                    else
                    {
                        int start = idx;
                        while (idx < para.Length && !Char.IsWhiteSpace(para[idx]) && !IsWideCjkChar(para[idx]))
                            idx++;
                        tokens.Add(para.Substring(start, idx - start));
                    }
                }

                string current = "";
                for (int t = 0; t < tokens.Count; t++)
                {
                    string tok = tokens[t];
                    if (tok == " " && current.Length == 0) continue;
                    string candidate = current + tok;
                    if (EstimateTextWidthMm(candidate, heightMm) <= maxWidthMm)
                    {
                        current = candidate;
                        continue;
                    }
                    if (current.Trim().Length > 0)
                    {
                        outputLines.Add(current.TrimEnd());
                        current = tok == " " ? "" : tok;
                        if (current.Length > 0 && EstimateTextWidthMm(current, heightMm) > maxWidthMm)
                        {
                            // Single ASCII token wider than maxWidthMm: split by character.
                            string piece = "";
                            for (int c = 0; c < current.Length; c++)
                            {
                                string next = piece + current[c];
                                if (piece.Length > 0 && EstimateTextWidthMm(next, heightMm) > maxWidthMm)
                                {
                                    outputLines.Add(piece);
                                    piece = current[c].ToString();
                                }
                                else
                                {
                                    piece = next;
                                }
                            }
                            current = piece;
                        }
                    }
                    else
                    {
                        // Current line is empty and token itself exceeds maxWidthMm: split by character.
                        string piece = "";
                        for (int c = 0; c < tok.Length; c++)
                        {
                            string next = piece + tok[c];
                            if (piece.Length > 0 && EstimateTextWidthMm(next, heightMm) > maxWidthMm)
                            {
                                outputLines.Add(piece);
                                piece = tok[c].ToString();
                            }
                            else
                            {
                                piece = next;
                            }
                        }
                        current = piece;
                    }
                }
                if (current.Trim().Length > 0)
                    outputLines.Add(current.TrimEnd());
            }

            if (outputLines.Count > maxLines)
            {
                var merged = new List<string>();
                for (int i = 0; i < maxLines - 1; i++)
                    merged.Add(outputLines[i]);
                var tailParts = new List<string>();
                for (int i = maxLines - 1; i < outputLines.Count; i++)
                {
                    if (!String.IsNullOrWhiteSpace(outputLines[i]))
                        tailParts.Add(outputLines[i].Trim());
                }
                merged.Add(String.Join(" ", tailParts.ToArray()));
                outputLines = merged;
            }
            return String.Join("\n", outputLines.ToArray());
        }

        internal static double FitTextHeightMm(string text, double maxWidthMm, double preferredHeightMm, double minHeightMm = 1.2)
        {
            if (!(preferredHeightMm > 0) || Double.IsInfinity(preferredHeightMm))
                return minHeightMm > 0 ? minHeightMm : 1.2;
            double floor = minHeightMm > 0 ? Math.Min(minHeightMm, preferredHeightMm) : 1.0;
            if (String.IsNullOrWhiteSpace(text) || !(maxWidthMm > 0) || Double.IsInfinity(maxWidthMm))
                return preferredHeightMm;
            double widthAtPref = EstimateTextWidthMm(text, preferredHeightMm);
            if (widthAtPref <= maxWidthMm || widthAtPref <= 0.0)
                return preferredHeightMm;
            double scaled = preferredHeightMm * (maxWidthMm / widthAtPref);
            return Math.Max(floor, Math.Min(preferredHeightMm, scaled));
        }

        internal static string FormatPageTitle(string title)
        {
            if (String.IsNullOrWhiteSpace(title)) return title;
            string normalized = title.Replace("\r\n", "\n").Replace('\r', '\n');
            if (normalized.IndexOf('\n') >= 0) return title;
            const double maxTitleWidthMm = 84.0;
            const double titleFontHeightMm = 3.5;
            double totalWidth = EstimateTextWidthMm(normalized, titleFontHeightMm);
            if (totalWidth <= maxTitleWidthMm) return title;
            if (totalWidth <= maxTitleWidthMm * 2.0)
            {
                double balancedWidth = Math.Min(maxTitleWidthMm, Math.Max(42.0, totalWidth / 2.0 + 1.45 * titleFontHeightMm));
                string balanced = WrapTextToWidth(normalized, balancedWidth, titleFontHeightMm, 2);
                if (EstimateTextWidthMm(balanced, titleFontHeightMm) <= maxTitleWidthMm)
                    return balanced;
            }
            return WrapTextToWidth(normalized, maxTitleWidthMm, titleFontHeightMm, 2);
        }

        internal static string FitTextToSingleLineWidth(string text, double maxMm, double fontHeightMm)
        {
            if (String.IsNullOrWhiteSpace(text)) return text ?? "";
            string norm = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            var sb = new System.Text.StringBuilder(norm.Length);
            bool prevSpace = false;
            for (int i = 0; i < norm.Length; i++)
            {
                char ch = norm[i];
                if (ch == '\n' || ch == '\t')
                {
                    bool prevCjk = sb.Length > 0 && IsWideCjkChar(sb[sb.Length - 1]);
                    int nextIdx = i + 1;
                    while (nextIdx < norm.Length && Char.IsWhiteSpace(norm[nextIdx])) nextIdx++;
                    bool nextCjk = nextIdx < norm.Length && IsWideCjkChar(norm[nextIdx]);
                    if (prevCjk && nextCjk)
                    {
                        prevSpace = false;
                    }
                    else if (!prevSpace && sb.Length > 0 && nextIdx < norm.Length)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else if (Char.IsWhiteSpace(ch))
                {
                    if (!prevSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else
                {
                    sb.Append(ch);
                    prevSpace = false;
                }
            }
            string singleLine = sb.ToString().Trim();
            if (!(maxMm > 0.0) || Double.IsInfinity(maxMm) || !(fontHeightMm > 0.0) || Double.IsInfinity(fontHeightMm))
                return singleLine;
            if (EstimateTextWidthMm(singleLine, fontHeightMm) <= maxMm)
                return singleLine;
            double ellipsisW = Math.Max(EstimateTextWidthMm("…", fontHeightMm), 1.45 * fontHeightMm);
            double budget = maxMm - ellipsisW;
            if (budget <= 0.0) return "…";
            double acc = 0.0;
            int cut = 0;
            for (int i = 0; i < singleLine.Length; i++)
            {
                double cw = IsWideCjkChar(singleLine[i]) ? (1.45 * fontHeightMm) : (0.78 * fontHeightMm);
                if (acc + cw > budget) break;
                acc += cw;
                cut = i + 1;
            }
            if (cut <= 0) return "…";
            string prefix = singleLine.Substring(0, cut).TrimEnd(' ', '\t', '（', '(', '【', '[', '·', '-', '/', '、', '，', ',');
            if (prefix.Length == 0) prefix = singleLine.Substring(0, cut).TrimEnd();
            return prefix + "…";
        }

        internal static MultiLangString Localized(string value)
        {
            var text = new MultiLangString();
            text.AddString(ISOCode.Language.L_en_US, value);
            text.AddString(ISOCode.Language.L_zh_CN, value);
            return text;
        }

        private static void RequireArea(PointD bottomLeft, PointD topRight)
        {
            if (new[] { bottomLeft.X, bottomLeft.Y, topRight.X, topRight.Y }.Any(
                value => Double.IsNaN(value) || Double.IsInfinity(value)) ||
                !(topRight.X > bottomLeft.X && topRight.Y > bottomLeft.Y))
                throw new ArgumentException("Supply a finite positive width and height.");
        }

        private static SymbolVariant Variant(Page page, string library, string symbol, int variant)
        { return EplanApiToolkit.SymbolVariantCache.Get(page.Project, library, symbol, variant); }

        private static SymbolReference PlaceSymbol(Page page, string symbol, int variant, PointD origin)
        {
            var placed = SymbolReference.Create(Variant(page, "SPECIAL", symbol, variant), page);
            placed.Location = origin;
            return placed;
        }

        private static AnyPropertyId Property(int id)
        {
            var property = new AnyPropertyId();
            property.AsInt = id;
            return property;
        }

        private static G.PropertyPlacement ReplaceLabel(SymbolReference symbol, AnyPropertyId property, PointD offset,
            double height, G.TextBase.JustificationType align)
        {
            if (!symbol.UseLocalPropertyPlacements) symbol.SwitchLocalPropertyPlacements(true);
            foreach (var existing in symbol.PropertyPlacements.Where(item => {
                AnyPropertyId shown = item.DisplayedProperty;
                if (property.AsInt == 20011 || property.AsInt == 20031)
                    return shown.AsInt == 20011 || shown.AsInt == 20031;
                return shown.AsInt == property.AsInt && shown.Index == property.Index;
            }).ToArray())
                existing.Remove();
            return EplanApiToolkit.AppendProperty(symbol, property, offset, height, align);
        }
    }
}

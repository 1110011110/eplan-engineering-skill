using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;

namespace EplanEngineering.Runtime
{
    public static partial class EplanApiToolkit
    {
        private sealed class DxfPair
        {
            public int Code;
            public string Value;
        }

        /// <summary>Reads supported ASCII DXF entities from model-space ENTITIES. Scale maps DXF drawing units to millimeters.</summary>
        public static IList<Placement> RenderDxfGeometry(Page page, string dxfPath, PointD offset, double scale,
            Encoding encoding = null)
        {
            using (var reader = new StreamReader(dxfPath, encoding ?? new UTF8Encoding(false, true), true))
                return RenderDxfGeometry(page, ReadDxfGeometry(reader), offset, scale);
        }

        public static IList<DxfEntity> ReadDxfGeometry(TextReader reader)
        {
            if (reader == null)
                throw new ArgumentNullException("reader");
            var result = new List<DxfEntity>();
            bool inEntities = false;
            bool sawEntities = false;
            string entity = null;
            var fields = new List<DxfPair>();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                int code;
                string value = reader.ReadLine();
                if (!Int32.TryParse(line.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out code) ||
                    value == null)
                    throw new InvalidDataException("Expected decimal group-code and value pairs in an ASCII DXF.");
                if (code == 0)
                {
                    if (inEntities && entity != null)
                        AddDxfEntity(result, entity, fields);
                    fields.Clear();
                    entity = value.Trim().ToUpperInvariant();
                    if (entity == "ENDSEC" || entity == "EOF" || entity == "SECTION")
                        inEntities = false;
                }
                else if (code == 2 && entity == "SECTION")
                {
                    inEntities = value.Trim().Equals("ENTITIES", StringComparison.OrdinalIgnoreCase);
                    sawEntities |= inEntities;
                    entity = null;
                }
                else if (inEntities && entity != null)
                    fields.Add(new DxfPair { Code = code, Value = value });
            }
            if (inEntities && entity != null)
                AddDxfEntity(result, entity, fields);
            if (!sawEntities)
                throw new InvalidDataException("The DXF has no ENTITIES section.");
            return result;
        }

        private static void AddDxfEntity(ICollection<DxfEntity> result, string name, IList<DxfPair> fields)
        {
            if (!new[] { "LINE", "CIRCLE", "ARC", "LWPOLYLINE", "TEXT" }.Contains(name) ||
                fields.Any(field => field.Code == 67 && field.Value.Trim() == "1"))
                return;
            var data = new DxfEntity { Type = name, ColorId = 7 };
            if (name == "LINE")
                data.Points = new[] { DxfPoint(fields, 10, 20), DxfPoint(fields, 11, 21) };
            else if (name == "LWPOLYLINE")
            {
                var points = new List<PointD>();
                var bulges = new List<double>();
                double? x = null;
                foreach (var item in fields)
                {
                    if (item.Code == 10)
                        x = DxfNumber(item.Value);
                    else if (item.Code == 20 && x.HasValue)
                    {
                        points.Add(new PointD(x.Value, DxfNumber(item.Value)));
                        x = null;
                        bulges.Add(0);
                    }
                    else if (item.Code == 42 && bulges.Count > 0)
                        bulges[bulges.Count - 1] = DxfNumber(item.Value);
                }
                if (x.HasValue || points.Count < 2 || DxfValue(fields, 90, points.Count) != points.Count)
                    throw new InvalidDataException("Invalid LWPOLYLINE vertex list.");
                data.Points = points.ToArray();
                data.Bulges = bulges.ToArray();
                data.Closed = ((int)DxfValue(fields, 70, 0) & 1) != 0;
            }
            else
            {
                data.Points = new[] { DxfPoint(fields, 10, 20) };
                if (name == "TEXT")
                {
                    data.Text = fields.Where(item => item.Code == 1).Select(item => item.Value).FirstOrDefault();
                    data.TextHeight = DxfValue(fields, 40);
                    data.Rotation = DxfValue(fields, 50, 0);
                }
                else
                {
                    data.Radius = DxfValue(fields, 40);
                    if (name == "ARC")
                    {
                        data.StartAngle = DxfValue(fields, 50);
                        data.EndAngle = DxfValue(fields, 51);
                    }
                }
            }
            result.Add(data);
        }

        private static PointD DxfPoint(IList<DxfPair> fields, int xCode, int yCode)
        {
            return new PointD(DxfValue(fields, xCode), DxfValue(fields, yCode));
        }

        private static double DxfValue(IList<DxfPair> fields, int code, double? fallback = null)
        {
            var field = fields.FirstOrDefault(item => item.Code == code);
            if (field == null && !fallback.HasValue)
                throw new InvalidDataException("Required DXF group code missing: " + code);
            return field == null ? fallback.Value : DxfNumber(field.Value);
        }

        private static double DxfNumber(string value)
        {
            double parsed;
            if (!Double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ||
                Double.IsNaN(parsed) || Double.IsInfinity(parsed))
                throw new InvalidDataException("Invalid DXF numeric value.");
            return parsed;
        }
    }
}

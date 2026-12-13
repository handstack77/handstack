using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;

using apibridge.Entity;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace apibridge.Extensions
{
    public enum TemplateTarget
    {
        Text,
        PathSegment,
        Json
    }

    public static partial class TemplateBinder
    {
        public static string NormalizeParameterName(string parameterName)
        {
            return parameterName.Trim().TrimStart('@', '#', '$');
        }

        public static string Apply(string? template, IReadOnlyDictionary<string, object?> parameters, TemplateTarget target)
        {
            if (string.IsNullOrEmpty(template))
            {
                return "";
            }

            return ParameterRegex().Replace(template, match =>
            {
                var kind = match.Groups["kind"].Value;
                var name = match.Groups["name"].Value.Trim();
                parameters.TryGetValue(name, out var value);
                if (value == null || value == DBNull.Value)
                {
                    return kind == "#" && target == TemplateTarget.Json ? "null" : "";
                }

                var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                if (kind == "#")
                {
                    return JsonConvert.ToString(text);
                }

                return target == TemplateTarget.PathSegment ? Uri.EscapeDataString(text) : text;
            });
        }

        public static bool HasParameterReference(string? template)
        {
            return string.IsNullOrEmpty(template) == false && ParameterRegex().IsMatch(template);
        }

        public static JObject BuildParameterObject(IEnumerable<BridgeParameterMap> parameterMaps, IReadOnlyDictionary<string, object?> parameters)
        {
            var result = new JObject();
            foreach (var parameterMap in parameterMaps)
            {
                var name = NormalizeParameterName(parameterMap.Name);
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                parameters.TryGetValue(name, out var value);
                result[name] = ToTypedToken(parameterMap.DbType, value);
            }

            return result;
        }

        public static JToken ToTypedToken(string dbTypeName, object? value)
        {
            if (value == null || value == DBNull.Value)
            {
                return JValue.CreateNull();
            }

            var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            if (Enum.TryParse<DbType>(dbTypeName, true, out var dbType) == false)
            {
                return new JValue(text);
            }

            switch (dbType)
            {
                case DbType.Byte:
                case DbType.SByte:
                case DbType.Int16:
                case DbType.Int32:
                case DbType.Int64:
                case DbType.UInt16:
                case DbType.UInt32:
                case DbType.UInt64:
                    if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longValue))
                    {
                        return new JValue(longValue);
                    }
                    break;
                case DbType.Decimal:
                case DbType.Currency:
                case DbType.VarNumeric:
                case DbType.Double:
                case DbType.Single:
                    if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var decimalValue))
                    {
                        return new JValue(decimalValue);
                    }
                    break;
                case DbType.Boolean:
                    var normalized = text.Trim().ToLowerInvariant();
                    if (normalized is "true" or "y" or "yes" or "1")
                    {
                        return new JValue(true);
                    }

                    if (normalized is "false" or "n" or "no" or "0")
                    {
                        return new JValue(false);
                    }
                    break;
            }

            if (string.IsNullOrEmpty(text) && dbType != DbType.String && dbType != DbType.AnsiString && dbType != DbType.StringFixedLength && dbType != DbType.AnsiStringFixedLength)
            {
                return JValue.CreateNull();
            }

            return new JValue(text);
        }

        [GeneratedRegex(@"\{(?<kind>[#@])(?<name>[^}]+)\}")]
        private static partial Regex ParameterRegex();
    }
}

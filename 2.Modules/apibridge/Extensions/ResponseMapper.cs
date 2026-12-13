using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace apibridge.Extensions
{
    public sealed class MappedTable
    {
        public List<string> Columns { get; } = [];

        public List<JObject> Rows { get; } = [];

        public string ToMeta()
        {
            var builder = new StringBuilder(256);
            foreach (var column in Columns)
            {
                builder.Append(column).Append(':').Append(ResponseMapper.ToMetaType(Rows.Select(row => row[column]))).Append(';');
            }

            return builder.ToString();
        }

        public JObject ToFormValue()
        {
            var result = new JObject();
            var first = Rows.FirstOrDefault();
            foreach (var column in Columns)
            {
                result[column] = first?[column]?.DeepClone() ?? JValue.CreateNull();
            }

            return result;
        }

        public JArray ToGridValue()
        {
            var result = new JArray();
            foreach (var row in Rows)
            {
                var item = new JObject();
                foreach (var column in Columns)
                {
                    item[column] = row[column]?.DeepClone() ?? JValue.CreateNull();
                }

                result.Add(item);
            }

            return result;
        }
    }

    public static class ResponseMapper
    {
        public const string ValueColumnName = "Value";

        public static JToken? SelectPath(JToken? root, string? path)
        {
            if (root == null || string.IsNullOrWhiteSpace(path) || path.Trim() == "$" || path.Trim() == ".")
            {
                return root;
            }

            var current = root;
            foreach (var segment in path.Trim().TrimStart('$').Trim('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                if (current is JObject jObject)
                {
                    var property = jObject.Properties().FirstOrDefault(item => item.Name.Equals(segment, StringComparison.Ordinal))
                        ?? jObject.Properties().FirstOrDefault(item => item.Name.Equals(segment, StringComparison.OrdinalIgnoreCase));
                    current = property?.Value;
                }
                else if (current is JArray jArray && int.TryParse(segment, out var index) && index >= 0 && index < jArray.Count)
                {
                    current = jArray[index];
                }
                else
                {
                    return null;
                }

                if (current == null)
                {
                    return null;
                }
            }

            return current;
        }

        public static MappedTable ToTable(JToken? token)
        {
            var table = new MappedTable();
            if (token == null || token.Type == JTokenType.Null || token.Type == JTokenType.Undefined)
            {
                return table;
            }

            if (token is JArray array)
            {
                foreach (var item in array)
                {
                    AddRow(table, item);
                }
            }
            else
            {
                AddRow(table, token);
            }

            return table;
        }

        public static string ToMetaType(IEnumerable<JToken?> values)
        {
            var types = values.Where(item => item != null && item.Type != JTokenType.Null && item.Type != JTokenType.Undefined).Select(item => item!.Type).Distinct().ToList();
            if (types.Count == 0)
            {
                return "string";
            }

            if (types.All(item => item == JTokenType.Integer))
            {
                return "number";
            }

            if (types.All(item => item is JTokenType.Integer or JTokenType.Float))
            {
                return "numeric";
            }

            if (types.All(item => item == JTokenType.Boolean))
            {
                return "bool";
            }

            if (types.All(item => item == JTokenType.Date))
            {
                return "date";
            }

            return "string";
        }

        private static void AddRow(MappedTable table, JToken item)
        {
            var row = new JObject();
            if (item is JObject jObject)
            {
                foreach (var property in jObject.Properties())
                {
                    row[property.Name] = Flatten(property.Value);
                    if (table.Columns.Contains(property.Name) == false)
                    {
                        table.Columns.Add(property.Name);
                    }
                }
            }
            else
            {
                row[ValueColumnName] = Flatten(item);
                if (table.Columns.Contains(ValueColumnName) == false)
                {
                    table.Columns.Add(ValueColumnName);
                }
            }

            table.Rows.Add(row);
        }

        private static JToken Flatten(JToken value)
        {
            return value.Type switch
            {
                JTokenType.Object or JTokenType.Array => new JValue(value.ToString(Formatting.None)),
                JTokenType.Undefined => JValue.CreateNull(),
                _ => value.DeepClone()
            };
        }
    }
}

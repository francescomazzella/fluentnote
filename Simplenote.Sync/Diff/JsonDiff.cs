using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Simplenote.Sync.Diff
{
    /// <summary>Port of apply_object_diff and apply_list_diff from node-simperium's jsondiff.js.</summary>
    public static class JsonDiff
    {
        public static JsonObject ApplyObjectDiff(JsonObject source, JsonObject diff)
        {
            JsonObject patched = (JsonObject)source.DeepClone();
            foreach ((string key, JsonNode? operationNode) in diff)
            {
                JsonObject operation = AsObject(operationNode);
                JsonNode? value = operation["v"];
                switch (GetOperation(operation))
                {
                    case "+":
                    case "r":
                        patched[key] = value?.DeepClone();
                        break;
                    case "-":
                        patched.Remove(key);
                        break;
                    case "I":
                        patched[key] = AddNumbers(patched[key], value);
                        break;
                    case "L":
                        patched[key] = ApplyListDiff(AsArray(patched[key]), AsObject(value));
                        break;
                    case "O":
                        patched[key] = ApplyObjectDiff(AsObject(patched[key]), AsObject(value));
                        break;
                    case "d":
                        patched[key] = ApplyTextDelta(GetString(patched[key]), GetString(value));
                        break;
                    default:
                        throw new FormatException($"Unknown jsondiff operation for '{key}'.");
                }
            }

            return patched;
        }

        public static JsonArray ApplyListDiff(JsonArray source, JsonObject diff)
        {
            List<JsonNode?> patched = [.. source.Select(item => item?.DeepClone())];
            List<int> deleted = [];

            // In index order. jsondiff.js sorts the indexes as text, so "10" comes before "9" there and
            // additions past the tenth item land in the wrong place; numeric order gives the intended list.
            foreach (string key in diff.Select(pair => pair.Key).OrderBy(key => int.Parse(key, NumberStyles.None, CultureInfo.InvariantCulture)))
            {
                int index = int.Parse(key, NumberStyles.None, CultureInfo.InvariantCulture);
                int position = index - deleted.Count(deletedIndex => deletedIndex <= index);
                JsonObject operation = AsObject(diff[key]);
                JsonNode? value = operation["v"];

                switch (GetOperation(operation))
                {
                    case "+":
                        if (position < patched.Count)
                        {
                            patched.RemoveAt(position);
                        }

                        patched.InsertRange(Math.Min(position, patched.Count), value is JsonArray items ? items.Select(item => item?.DeepClone()) : [value?.DeepClone()]);
                        break;
                    case "-":
                        patched.RemoveAt(position);
                        deleted.Add(position);
                        break;
                    case "r":
                        patched[position] = value?.DeepClone();
                        break;
                    case "I":
                        patched[position] = AddNumbers(patched[position], value);
                        break;
                    case "L":
                        patched[position] = ApplyListDiff(AsArray(patched[position]), AsObject(value));
                        break;
                    case "O":
                        patched[position] = ApplyObjectDiff(AsObject(patched[position]), AsObject(value));
                        break;
                    case "d":
                        patched[position] = ApplyTextDelta(GetString(patched[position]), GetString(value));
                        break;
                    default:
                        throw new FormatException($"Unknown jsondiff list operation at index {key}.");
                }
            }

            return [.. patched];
        }

        public static string ApplyTextDelta(string text, string delta)
        {
            StringBuilder result = new(text.Length);
            int pointer = 0;
            foreach (string token in delta.Split('\t'))
            {
                if (token.Length == 0)
                {
                    continue;
                }

                string parameter = token[1..];
                switch (token[0])
                {
                    case '+':
                        result.Append(Uri.UnescapeDataString(parameter));
                        break;
                    case '=':
                    case '-':
                        int count = int.Parse(parameter, NumberStyles.None, CultureInfo.InvariantCulture);
                        if (pointer + count > text.Length)
                        {
                            throw new FormatException("Text delta is longer than the source text.");
                        }

                        if (token[0] == '=')
                        {
                            result.Append(text, pointer, count);
                        }

                        pointer += count;
                        break;
                    default:
                        throw new FormatException($"Invalid text delta token '{token}'.");
                }
            }

            return pointer == text.Length
                ? result.ToString()
                : throw new FormatException("Text delta does not match the source text length.");
        }

        public static JsonObject CreateObjectDiff(JsonObject from, JsonObject to)
        {
            JsonObject diff = [];
            foreach ((string key, JsonNode? value) in from)
            {
                if (!to.TryGetPropertyValue(key, out JsonNode? target))
                {
                    diff[key] = new JsonObject { ["o"] = "-" };
                }
                else if (!JsonNode.DeepEquals(value, target))
                {
                    diff[key] = CreateValueDiff(value, target);
                }
            }

            foreach ((string key, JsonNode? target) in to)
            {
                if (!from.ContainsKey(key))
                {
                    diff[key] = new JsonObject { ["o"] = "+", ["v"] = target?.DeepClone() };
                }
            }

            return diff;
        }

        public static string CreateTextDelta(string from, string to)
        {
            int limit = Math.Min(from.Length, to.Length);
            int prefix = 0;
            while (prefix < limit && from[prefix] == to[prefix])
            {
                prefix++;
            }

            // never split emoji
            if (prefix > 0 && char.IsHighSurrogate(from[prefix - 1]))
            {
                prefix--;
            }

            int suffix = 0;
            while (suffix < limit - prefix && from[^(suffix + 1)] == to[^(suffix + 1)])
            {
                suffix++;
            }

            if (suffix > 0 && char.IsLowSurrogate(from[^suffix]))
            {
                suffix--;
            }

            List<string> tokens = [];
            if (prefix > 0)
            {
                tokens.Add(string.Create(CultureInfo.InvariantCulture, $"={prefix}"));
            }

            int removed = from.Length - prefix - suffix;
            if (removed > 0)
            {
                tokens.Add(string.Create(CultureInfo.InvariantCulture, $"-{removed}"));
            }

            string inserted = to.Substring(prefix, to.Length - prefix - suffix);
            if (inserted.Length > 0)
            {
                tokens.Add("+" + EncodeUri(inserted));
            }

            if (suffix > 0)
            {
                tokens.Add(string.Create(CultureInfo.InvariantCulture, $"={suffix}"));
            }

            return string.Join('\t', tokens);
        }

        private static JsonObject CreateValueDiff(JsonNode? from, JsonNode? to)
        {
            if (from is JsonValue && to is JsonValue
                && from.GetValueKind() == JsonValueKind.String && to.GetValueKind() == JsonValueKind.String)
            {
                return new JsonObject { ["o"] = "d", ["v"] = CreateTextDelta(from.GetValue<string>(), to.GetValue<string>()) };
            }

            if (from is JsonObject fromObject && to is JsonObject toObject)
            {
                return new JsonObject { ["o"] = "O", ["v"] = CreateObjectDiff(fromObject, toObject) };
            }

            // lists, numbers, booleans and type changes: replace the whole value
            return new JsonObject { ["o"] = "r", ["v"] = to?.DeepClone() };
        }

        private static string EncodeUri(string text)
        {
            const string Unescaped = "-_.!~*'();/?:@&=+$,# ";
            StringBuilder result = new(text.Length);
            Span<byte> bytes = stackalloc byte[4];
            foreach (Rune rune in text.EnumerateRunes())
            {
                if (rune.IsAscii && (char.IsAsciiLetterOrDigit((char)rune.Value) || Unescaped.Contains((char)rune.Value, StringComparison.Ordinal)))
                {
                    result.Append((char)rune.Value);
                    continue;
                }

                int count = rune.EncodeToUtf8(bytes);
                foreach (byte value in bytes[..count])
                {
                    result.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
                }
            }

            return result.ToString();
        }

        private static string GetOperation(JsonObject operation)
        {
            return operation["o"]?.GetValue<string>() ?? throw new FormatException("jsondiff operation without 'o'.");
        }

        private static JsonObject AsObject(JsonNode? node)
        {
            return node as JsonObject ?? throw new FormatException("Expected a JSON object.");
        }

        private static JsonArray AsArray(JsonNode? node)
        {
            return node as JsonArray ?? throw new FormatException("Expected a JSON array.");
        }

        private static string GetString(JsonNode? node)
        {
            return node?.GetValue<string>() ?? throw new FormatException("Expected a JSON string.");
        }

        private static JsonValue AddNumbers(JsonNode? current, JsonNode? increment)
        {
            double sum = ToDouble(current) + ToDouble(increment);
            return sum == Math.Floor(sum) && Math.Abs(sum) < long.MaxValue ? JsonValue.Create((long)sum) : JsonValue.Create(sum);
        }

        // Parsed JSON converts to double; a number set from code keeps its own type (int, long...)
        private static double ToDouble(JsonNode? node)
        {
            return node switch
            {
                null => 0,
                JsonValue value when value.TryGetValue(out double number) => number,
                JsonValue value when value.TryGetValue(out long number) => number,
                JsonValue value when value.TryGetValue(out int number) => number,
                _ => throw new FormatException("Expected a JSON number."),
            };
        }
    }
}

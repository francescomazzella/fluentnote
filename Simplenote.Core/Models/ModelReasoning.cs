using System.Text.Json;

namespace Simplenote.Core.Models
{
    public enum Reasoning
    {
        None,

        /// <summary>Reasons unless asked not to (Qwen3, SmolLM3).</summary>
        Optional,

        Always,
    }

    /// <summary>
    /// Whether a model reasons first. The catalog's fields for this are empty for every model, so it's read from the
    /// model's chat template, or guessed from its name before it's downloaded.
    /// </summary>
    public static class ModelReasoning
    {
        /// <summary>
        /// &lt;think&gt; in the template means it reasons; enable_thinking (Qwen3) or /no_think (SmolLM3) that it can stop.
        /// gpt-oss reasons without &lt;think&gt;, so then the name decides.
        /// </summary>
        public static Reasoning Of(string name, string? template)
        {
            return template is null || !template.Contains("<think>", StringComparison.Ordinal) ? FromName(name)
                : template.Contains("enable_thinking", StringComparison.Ordinal) || template.Contains("/no_think", StringComparison.Ordinal) ? Reasoning.Optional
                : Reasoning.Always;
        }

        /// <summary>Its chat_template: a string, or a list of named ones.</summary>
        public static string? TemplateFromTokenizerConfig(string json)
        {
            try
            {
                using JsonDocument config = JsonDocument.Parse(json);
                if (!config.RootElement.TryGetProperty("chat_template", out JsonElement template))
                {
                    return null;
                }

                return template.ValueKind switch
                {
                    JsonValueKind.String => template.GetString(),
                    JsonValueKind.Array => string.Concat(template.EnumerateArray()
                        .Where(named => named.ValueKind == JsonValueKind.Object && named.TryGetProperty("template", out JsonElement text) && text.ValueKind == JsonValueKind.String)
                        .Select(named => named.GetProperty("template").GetString())),
                    _ => null,
                };
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static Reasoning FromName(string name)
        {
            string lower = name.ToLowerInvariant();
            return lower.Contains("reasoning", StringComparison.Ordinal) || lower.Contains("-r1", StringComparison.Ordinal) || lower.Contains("gpt-oss", StringComparison.Ordinal)
                ? Reasoning.Always
                : lower.StartsWith("qwen3", StringComparison.Ordinal) || lower.StartsWith("smollm3", StringComparison.Ordinal) ? Reasoning.Optional
                : Reasoning.None;
        }
    }
}

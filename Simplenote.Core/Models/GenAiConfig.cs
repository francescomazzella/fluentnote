using System.Text.Json;

namespace Simplenote.Core.Models
{
    /// <summary>
    /// A model's genai_config.json, which says what it really runs on: Foundry Local's catalog can be wrong about it
    /// (a model it lists for the CPU can ask for CUDA here).
    /// </summary>
    public static class GenAiConfig
    {
        /// <summary>
        /// The execution providers the model asks for, as the config names them (cuda, webgpu, NvTensorRtRtx...); none
        /// means it runs on the CPU. Null if the text isn't a config.
        /// </summary>
        public static IReadOnlyList<string>? Providers(string json)
        {
            try
            {
                using JsonDocument config = JsonDocument.Parse(json);
                if (!config.RootElement.TryGetProperty("model", out JsonElement model))
                {
                    return null;
                }

                List<string> providers = [];
                Collect(model, providers);
                return providers;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>Whether an execution provider's full name ("CUDAExecutionProvider") is the config's short one ("cuda").</summary>
        public static bool IsSameProvider(string fullName, string configName)
        {
            return string.Equals(fullName.Replace("ExecutionProvider", string.Empty, StringComparison.OrdinalIgnoreCase), configName,
                StringComparison.OrdinalIgnoreCase);
        }

        // Each part of a model (its decoder, and a vision or speech encoder when it has one) has session options of its own
        private static void Collect(JsonElement element, List<string> providers)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.NameEquals("provider_options") && property.Value.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement option in property.Value.EnumerateArray().Where(option => option.ValueKind == JsonValueKind.Object))
                    {
                        providers.AddRange(option.EnumerateObject().Select(provider => provider.Name)
                            .Where(name => !providers.Contains(name, StringComparer.OrdinalIgnoreCase)));
                    }
                }
                else
                {
                    Collect(property.Value, providers);
                }
            }
        }
    }
}

using Simplenote.Core.Models;

namespace Simplenote.Core.Tests
{
    public sealed class GenAiConfigTests
    {
        // Trimmed from qwen3-0.6b-generic-cpu-dq44:2, which Foundry Local's catalog lists for the CPU
        private const string NeedsCuda = """
            {
                "model": {
                    "context_length": 40960,
                    "decoder": {
                        "session_options": {
                            "log_id": "onnxruntime-genai",
                            "provider_options": [ { "cuda": { "enable_cuda_graph": "0" } } ]
                        },
                        "filename": "model.onnx"
                    },
                    "type": "qwen3"
                },
                "search": { "max_length": 40960 }
            }
            """;

        // Trimmed from qwen2.5-0.5b-instruct-generic-cpu:4
        private const string CpuOnly = """
            {
                "model": {
                    "decoder": { "session_options": { "log_id": "onnxruntime-genai", "provider_options": [] } },
                    "type": "qwen2"
                }
            }
            """;

        [Fact]
        public void ReadsTheProvidersTheModelAsksFor()
        {
            Assert.Equal(["cuda"], GenAiConfig.Providers(NeedsCuda));
            Assert.Empty(GenAiConfig.Providers(CpuOnly)!);
        }

        [Fact]
        public void CollectsThemFromEveryPartOfTheModel()
        {
            const string Vision = """
                {
                    "model": {
                        "decoder": { "session_options": { "provider_options": [ { "webgpu": {} } ] } },
                        "vision": { "session_options": { "provider_options": [ { "webgpu": {} }, { "dml": {} } ] } }
                    }
                }
                """;

            Assert.Equal(["webgpu", "dml"], GenAiConfig.Providers(Vision));
        }

        [Fact]
        public void SomethingElseIsntAConfig()
        {
            Assert.Null(GenAiConfig.Providers("not json"));
            Assert.Null(GenAiConfig.Providers("""{ "search": {} }"""));
        }

        [Theory]
        [InlineData("CUDAExecutionProvider", "cuda", true)]
        [InlineData("NvTensorRTRTXExecutionProvider", "NvTensorRtRtx", true)]
        [InlineData("WebGpuExecutionProvider", "webgpu", true)]
        [InlineData("CUDAExecutionProvider", "webgpu", false)]
        public void MatchesFullAndShortProviderNames(string fullName, string configName, bool same)
        {
            Assert.Equal(same, GenAiConfig.IsSameProvider(fullName, configName));
        }
    }
}

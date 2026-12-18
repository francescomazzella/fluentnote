using Simplenote.Core.Models;

namespace Simplenote.Core.Tests
{
    public sealed class ModelReasoningTests
    {
        // The end of Qwen3's chat_template.jinja
        private const string Qwen3Template = """
            {%- if add_generation_prompt %}
                {{- '<|im_start|>assistant\n' }}
                {%- if enable_thinking is defined and enable_thinking is false %}
                    {{- '<think>\n\n</think>\n\n' }}
                {%- endif %}
            {%- endif %}
            """;

        private const string R1Template = "{% if add_generation_prompt %}{{'<｜Assistant｜><think>\\n'}}{% endif %}";

        private const string Phi3Template = "{% for message in messages %}{{'<|user|>\n' + message['content'] + '<|end|>\n'}}{% endfor %}";

        [Theory]
        [InlineData("qwen3-0.6b-generic-cpu:4", Qwen3Template, Reasoning.Optional)]
        [InlineData("deepseek-r1-distill-qwen-7b-generic-cpu:4", R1Template, Reasoning.Always)]
        [InlineData("my-thinker", R1Template, Reasoning.Always)]
        [InlineData("Phi-3-mini-4k-instruct-generic-cpu:3", Phi3Template, Reasoning.None)]
        [InlineData("gpt-oss-20b-generic-cpu:1", Phi3Template, Reasoning.Always)]
        public void TheTemplateTellsWhenThereIsOne(string name, string template, Reasoning expected)
        {
            Assert.Equal(expected, ModelReasoning.Of(name, template));
        }

        [Theory]
        [InlineData("Phi-4-mini-reasoning-generic-cpu:3", Reasoning.Always)]
        [InlineData("deepseek-r1-distill-llama-8b-generic-cpu:4", Reasoning.Always)]
        [InlineData("qwen3-1.7b-generic-cpu:2", Reasoning.Optional)]
        [InlineData("smollm3-3b-generic-cpu:1", Reasoning.Optional)]
        [InlineData("qwen2.5-7b-instruct-generic-cpu:4", Reasoning.None)]
        public void TheNameTellsBeforeDownloading(string name, Reasoning expected)
        {
            Assert.Equal(expected, ModelReasoning.Of(name, null));
        }

        [Fact]
        public void TheTemplateIsReadFromTheTokenizerConfig()
        {
            Assert.Equal("{{ messages }}", ModelReasoning.TemplateFromTokenizerConfig("""{ "chat_template": "{{ messages }}" }"""));
            Assert.Equal("<think>", ModelReasoning.TemplateFromTokenizerConfig("""{ "chat_template": [{ "name": "default", "template": "<think>" }] }"""));
            Assert.Null(ModelReasoning.TemplateFromTokenizerConfig("""{ "eos_token": "<|end|>" }"""));
            Assert.Null(ModelReasoning.TemplateFromTokenizerConfig("not json"));
        }
    }
}

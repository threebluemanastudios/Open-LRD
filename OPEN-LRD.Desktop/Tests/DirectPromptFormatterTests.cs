using System;
using OPEN_LRD.Desktop.Services;
using OPEN_LRD.Reasoning;

namespace OPEN_LRD.Desktop.Tests
{
    internal static class DirectPromptFormatterTests
    {
        public static void RunAll()
        {
            TestHarness.Run("Direct prompt formatter: Phi framing is exact", PhiFraming);
            TestHarness.Run("Direct prompt formatter: ChatML is the fallback", ChatMlFraming);
            TestHarness.Run("Direct prompt formatter: Phi wins when both are present", PhiPrecedence);
            TestHarness.Run("Direct prompt formatter: disabled framing returns the prompt", DisabledFraming);
            TestHarness.Run("Direct prompt formatter: Code template is the explicit code template", CodeTemplate);
            TestHarness.Run("Direct prompt formatter: unknown template ids are refused", UnknownTemplate);
        }

        private static void PhiFraming()
        {
            string formatted = DirectPromptFormatter.ApplyChatFraming("hi", useChatTemplate: true, hasPhi: true, hasChatMl: false);
            TestHarness.AssertEqual("<|user|>hi<|end|><|assistant|>", formatted, "Phi framing must match the accepted format.");
        }

        private static void ChatMlFraming()
        {
            string formatted = DirectPromptFormatter.ApplyChatFraming("hi", useChatTemplate: true, hasPhi: false, hasChatMl: true);
            TestHarness.AssertEqual("<|im_start|>user\nhi<|im_end|>\n<|im_start|>assistant\n", formatted,
                "ChatML framing must remain the fallback.");
        }

        private static void PhiPrecedence()
        {
            string formatted = DirectPromptFormatter.ApplyChatFraming("hi", useChatTemplate: true, hasPhi: true, hasChatMl: true);
            TestHarness.AssertEqual("<|user|>hi<|end|><|assistant|>", formatted, "Phi framing must win when both tokenizer families exist.");
        }

        private static void DisabledFraming()
        {
            TestHarness.AssertEqual("hi", DirectPromptFormatter.ApplyChatFraming("hi", useChatTemplate: false, hasPhi: true, hasChatMl: true),
                "Disabled chat framing must leave the prompt untouched.");
        }

        private static void CodeTemplate()
        {
            string rendered = DirectPromptFormatter.ApplyTemplate("write a calculator", PromptTemplates.Code.Id);
            TestHarness.Assert(rendered.Contains("Return only one Python code block.", StringComparison.Ordinal),
                "Code template must require one Python block.");
            TestHarness.Assert(rendered.Contains("write a calculator", StringComparison.Ordinal),
                "Code template must include the request.");
            TestHarness.Assert(!rendered.Contains("\\boxed{}", StringComparison.Ordinal),
                "Code template must not use the RC boxed protocol.");
            TestHarness.Assert(rendered.Contains("CI", StringComparison.Ordinal) && rendered.Contains("uploads", StringComparison.Ordinal),
                "Code template must forbid boilerplate categories.");
        }

        private static void UnknownTemplate()
        {
            bool threw = false;
            try
            {
                DirectPromptFormatter.ApplyTemplate("x", "missing-template");
            }
            catch (ArgumentException)
            {
                threw = true;
            }
            TestHarness.Assert(threw, "Unknown direct prompt templates must be refused.");
        }
    }
}

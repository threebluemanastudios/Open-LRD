namespace OPEN_LRD.Reasoning
{
    /// <summary>
    /// Verbatim RC prompts from the ReasoningCache paper, Appendix N (Figures 17 and 18). Version 1.
    /// Source: `.plans/ReasoningCache.pdf`, pages 41 and 42. The figures are vector forms (`reasoning_prompt.pdf` and
    /// `summ_prompt.pdf`); the text was read from their glyph streams through the font's ToUnicode map.
    /// Placeholders: I_R uses {problem} and {curr_summary}; I_S uses {problem}, {existing_summary}, and {reasoning}.
    /// Literal braces are doubled ({{ }}) for PromptTemplate. Line breaks follow the figure layout.
    /// </summary>
    public static class RcPromptTexts
    {
        /// <summary>Version tag recorded with each run.</summary>
        public const string Version = "paper-appendix-N-v1";

        /// <summary>Figure 17: summary-conditioned reasoning prompt I_R.</summary>
        public const string ReasoningPrompt =
"You are given a maths problem. You may also be given a summary of a previous attempt to solve it. This previous attempt may or may not be correct.\n" +
"\n" +
"### PROBLEM\n" +
"{problem}\n" +
"\n" +
"### SUMMARY OF PREVIOUS ATTEMPT\n" +
"{curr_summary}\n" +
"\n" +
"### INSTRUCTIONS\n" +
"If no summary of a previous attempt is provided, solve the problem from scratch.\n" +
"If a summary of a previous attempt is provided, your task is to improve upon this attempt. You should rely on this summary to guide your thinking. Some examples of strategies you could use include:\n" +
"- Verifying the previous solution.\n" +
"- Proving the result in a different way.\n" +
"- Finding alternative problem-solving strategies.\n" +
"- Continuing from where the previous solution left off, assuming that the previous solution is incomplete.\n" +
"\n" +
"Reason step-by-step and return your final answer in \\boxed{{}}.";

        /// <summary>Figure 18: summarization prompt I_S.</summary>
        public const string SummaryPrompt =
"You are given a maths problem and a candidate solution to it. You may also be given a summary of a previous candidate solution to the problem. If this is provided, you may assume that the current candidate solution was generated conditioned on the summary of the previous candidate solution.\n" +
"\n" +
"Your task is to write a summary of the current candidate solution. The new summary you generate should possess the following characteristics:\n" +
"- It should provide a detailed overview of what occurred in the current candidate solution. This may include a summary of the high-level problem-solving strategy, a description of theorems used, verification attempts, calculations and logical deductions etc.\n" +
"- It should summarize the current candidate solution in light of any previous summaries, if provided. We should be able to understand the relationship between the previous solution and the current solution by reading the summary. Make sure any important information contained in the existing summary is retained in the new one.\n" +
"- It should be no more than two paragraph long and written in paragraph form, without headers or subheaders.\n" +
"- It should be written in the first person, as if though it is being written by the person solving the problem.\n" +
"- The candidate solution may not be complete. In this case, the summary should still attempt to summarize the partial solution.\n" +
"\n" +
"IMPORTANT: Do not under any circumstances add any additional reasoning not contained in the latest reasoning step. Your task is only to summarize what is given to you.\n" +
"\n" +
"### PROBLEM\n" +
"{problem}\n" +
"\n" +
"### EXISTING SUMMARY\n" +
"{existing_summary}\n" +
"\n" +
"### LATEST CANDIDATE SOLUTION\n" +
"{reasoning}";
    }
}

using System;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning;

namespace OPEN_LRD.Skills
{
    /// <summary>Per-run RC scratchpad tools. Only <see cref="Stage"/> is exposed.</summary>
    public static class ScratchpadSkills
    {
        /// <summary>Stages one intermediate answer or important fact for later reasoning turns.</summary>
        /// <param name="content">Content to stage; trimmed, non-empty, at most 1,000 characters, without \\boxed.</param>
        /// <returns><c>staged id=N count=N</c> or <c>duplicate id=N count=N</c>.</returns>
        [FunctionCapability(isDeterministic: false)]
        public static string Stage(string content)
        {
            ScratchpadStore store = ScratchpadStore.Current
                ?? throw new InvalidOperationException("The RC scratchpad is not active for this run.");
            ScratchpadStageResult result = store.Stage(content);
            return (result.Duplicate ? "duplicate" : "staged") + " id=" + result.Id + " count=" + result.Count;
        }
    }
}

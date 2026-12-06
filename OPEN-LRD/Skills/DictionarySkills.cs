using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OPEN_LRD.Foundations;
using OPEN_LRD.Reasoning.Consensus;

namespace OPEN_LRD.Skills
{
    /// <summary>Read-only, bounded dictionary inspection functions exposed to the tool dispatcher.</summary>
    public static class DictionarySkills
    {
        private const int MaximumItems = 16;
        private const int MaximumOutputCharacters = 4096;
        private const int MaximumStagedScan = 2048;

        /// <summary>Returns one symbol's identifier, character, sense, and trust state, or an empty string if absent.</summary>
        /// <param name="symbolId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string GetSymbol(string symbolId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(symbolId, nameof(symbolId));
            SymbolBox? trusted = core.GetTrustedSymbolBox(id);
            SymbolBox? staged = trusted is null ? core.GetUntrustedSymbolBox(id) : null;
            SymbolBox? box = trusted ?? staged;
            if (box is null) return string.Empty;
            string state = trusted is not null ? "TRUSTED" : "STAGED";
            string sense = box.GetSenseID()?.ToString("D") ?? "none";
            return $"[{state}][SYMBOL id={id:D} char='{box.GetSymbolChar()}' sense={sense}]";
        }

        /// <summary>Returns one word's identity fields, symbol IDs, reconstructed text, and trust state, or an empty string if absent.</summary>
        /// <param name="wordId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string GetWord(string wordId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(wordId, nameof(wordId));
            WordBox? trusted = core.GetTrustedWordBox(id);
            WordBox? staged = trusted is null ? core.GetUntrustedWordBox(id) : null;
            WordBox? box = trusted ?? staged;
            if (box is null) return string.Empty;
            string state = trusted is not null ? "TRUSTED" : "STAGED";
            var output = new StringBuilder();
            output.Append($"[{state}][WORD id={id:D} sense={box.GetSenseID()?.ToString("D") ?? "none"} " +
                $"usage={box.GetUsageID()?.ToString("D") ?? "none"} pos={box.GetPartOfSpeech()?.ToString() ?? "none"}]\n");
            output.Append("symbols=");
            output.Append(string.Join(",", (box.GetSymbols() ?? new List<Guid>()).Select(value => value.ToString("D"))));
            output.Append('\n');
            AppendBounded(output, "text=" + core.ReconstructWordText(id));
            return output.ToString();
        }

        /// <summary>Returns one sentence's sense, word IDs, reconstructed text, and trust state, or an empty string if absent.</summary>
        /// <param name="sentenceId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string GetSentence(string sentenceId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(sentenceId, nameof(sentenceId));
            SentenceBox? trusted = core.GetTrustedSentenceBox(id);
            SentenceBox? staged = trusted is null ? core.GetUntrustedSentenceBox(id) : null;
            SentenceBox? box = trusted ?? staged;
            if (box is null) return string.Empty;
            string state = trusted is not null ? "TRUSTED" : "STAGED";
            var output = new StringBuilder();
            output.Append($"[{state}][SENTENCE id={id:D} sense={box.GetSenseID()?.ToString("D") ?? "none"}]\n");
            output.Append("words=");
            output.Append(string.Join(",", (box.GetWords() ?? new List<Guid>()).Select(value => value.ToString("D"))));
            output.Append('\n');
            AppendBounded(output, "text=" + core.ReconstructSentenceText(id));
            return output.ToString();
        }

        /// <summary>Returns trusted sense membership counts, or an empty string if the sense is not trusted.</summary>
        /// <param name="senseId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string GetSense(string senseId)
        {
            Guid id = ParseId(senseId, nameof(senseId));
            SenseBox? sense = LRD_Core.Instance.GetTrustedSenseBox(id);
            if (sense is null) return string.Empty;
            return $"[TRUSTED][SENSE id={id:D} sentences={sense.GetSentenceCount()} " +
                $"leadingWords={sense.GetLeadingWordCount()} trailingWords={sense.GetTrailingWordCount()}]";
        }

        /// <summary>Returns a trusted usage's sentence and definition counts, or an empty string if it is not trusted.</summary>
        /// <param name="usageId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string GetUsage(string usageId)
        {
            Guid id = ParseId(usageId, nameof(usageId));
            UsageBox? usage = LRD_Core.Instance.GetTrustedUsageBox(id);
            if (usage is null) return string.Empty;
            return $"[TRUSTED][USAGE id={id:D} sentences={usage.GetSentenceCount()} definitions={usage.GetDefinitionCount()}]";
        }

        /// <summary>Returns a trusted group's name, sentence count, and up to 16 sentence IDs, or an empty string if it is not trusted.</summary>
        /// <param name="groupId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string GetGroup(string groupId)
        {
            Guid id = ParseId(groupId, nameof(groupId));
            GroupBox? group = LRD_Core.Instance.GetTrustedGroupBox(id);
            if (group is null) return string.Empty;
            IEnumerable<Guid> ids = (group.GetSentenceIDs() ?? new List<Guid>()).OrderBy(value => value).Take(MaximumItems);
            return $"[TRUSTED][GROUP id={id:D} name='{group.GetGroupingName() ?? ""}' count={group.GetSentenceCount()}] " +
                $"sentences={string.Join(",", ids.Select(value => value.ToString("D")))}";
        }

        /// <summary>Lists up to 16 trusted and staged symbols for a sense, in ID order.</summary>
        /// <param name="senseId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string ListSymbolsBySense(string senseId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(senseId, nameof(senseId));
            var output = new StringBuilder();
            int written = 0;
            foreach (Guid symbolId in core.GetTrustedSymbolsBySenseID(id).OrderBy(value => value))
            {
                if (written++ >= MaximumItems) break;
                AppendBounded(output, $"[TRUSTED][SYMBOL id={symbolId:D}]\n");
            }
            foreach (Guid symbolId in StagedSymbolsBySense(core, id))
            {
                if (written++ >= MaximumItems) break;
                AppendBounded(output, $"[STAGED][SYMBOL id={symbolId:D}]\n");
            }
            return output.ToString();
        }

        /// <summary>Lists up to 16 trusted and staged words for a sense, in ID order.</summary>
        /// <param name="senseId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string ListWordsBySense(string senseId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(senseId, nameof(senseId));
            var output = new StringBuilder();
            int written = 0;
            foreach (Guid wordId in core.GetTrustedWordsBySenseID(id).OrderBy(value => value))
            {
                if (written++ >= MaximumItems) break;
                AppendBounded(output, $"[TRUSTED][WORD id={wordId:D}] {core.ReconstructWordText(wordId)}\n");
            }
            foreach (Guid wordId in StagedWordsBySense(core, id))
            {
                if (written++ >= MaximumItems) break;
                AppendBounded(output, $"[STAGED][WORD id={wordId:D}] {core.ReconstructWordText(wordId)}\n");
            }
            return output.ToString();
        }

        /// <summary>Lists up to 16 trusted and staged sentences for a sense, in ID order.</summary>
        /// <param name="senseId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string ListSentencesBySense(string senseId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(senseId, nameof(senseId));
            var output = new StringBuilder();
            int written = 0;
            foreach (Guid sentenceId in core.GetTrustedSentencesBySenseID(id).OrderBy(value => value))
            {
                if (written++ >= MaximumItems) break;
                AppendBounded(output, $"[TRUSTED][SENTENCE id={sentenceId:D}] {core.ReconstructSentenceText(sentenceId)}\n");
            }
            foreach (Guid sentenceId in StagedSentencesBySense(core, id))
            {
                if (written++ >= MaximumItems) break;
                AppendBounded(output, $"[STAGED][SENTENCE id={sentenceId:D}] {core.ReconstructSentenceText(sentenceId)}\n");
            }
            return output.ToString();
        }

        /// <summary>Lists up to 16 trusted and staged words for a usage, in ID order.</summary>
        /// <param name="usageId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string ListWordsByUsage(string usageId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(usageId, nameof(usageId));
            var output = new StringBuilder();
            int written = 0;
            foreach (Guid wordId in core.GetTrustedWordsByUsageID(id).OrderBy(value => value))
            {
                if (written++ >= MaximumItems) break;
                AppendBounded(output, $"[TRUSTED][WORD id={wordId:D}] {core.ReconstructWordText(wordId)}\n");
            }
            foreach (Guid wordId in StagedWordsByUsage(core, id))
            {
                if (written++ >= MaximumItems) break;
                AppendBounded(output, $"[STAGED][WORD id={wordId:D}] {core.ReconstructWordText(wordId)}\n");
            }
            return output.ToString();
        }

        /// <summary>Lists up to 16 words of a trusted or staged sentence, with reconstructed text.</summary>
        /// <param name="sentenceId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string ListSentenceWords(string sentenceId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(sentenceId, nameof(sentenceId));
            SentenceBox? trusted = core.GetTrustedSentenceBox(id);
            SentenceBox? staged = trusted is null ? core.GetUntrustedSentenceBox(id) : null;
            SentenceBox? box = trusted ?? staged;
            if (box is null) return string.Empty;
            string state = trusted is not null ? "TRUSTED" : "STAGED";
            var output = new StringBuilder();
            output.Append($"[{state}][SENTENCE id={id:D}]\n");
            foreach (Guid wordId in (box.GetWords() ?? new List<Guid>()).Take(MaximumItems))
            {
                AppendBounded(output, $"[WORD id={wordId:D}] {core.ReconstructWordText(wordId)}\n");
            }
            return output.ToString();
        }

        /// <summary>Reconstructs trusted or staged sentence text, or returns an empty string if the sentence is absent.</summary>
        /// <param name="sentenceId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string ReconstructText(string sentenceId)
        {
            Guid id = ParseId(sentenceId, nameof(sentenceId));
            return LRD_Core.Instance.ReconstructSentenceText(id);
        }

        /// <summary>Requests promotion of a staged symbol through the configured consensus/approval gate.</summary>
        /// <param name="symbolId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string TrustSymbol(string symbolId) =>
            Trust(TrustCandidateKind.Symbol, ParseId(symbolId, nameof(symbolId)));

        /// <summary>Requests promotion of a staged word through the configured consensus/approval gate.</summary>
        /// <param name="wordId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string TrustWord(string wordId) =>
            Trust(TrustCandidateKind.Word, ParseId(wordId, nameof(wordId)));

        /// <summary>Requests promotion of a staged sentence whose dependencies are already trusted.</summary>
        /// <param name="sentenceId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string TrustSentence(string sentenceId) =>
            Trust(TrustCandidateKind.Sentence, ParseId(sentenceId, nameof(sentenceId)));

        /// <summary>Requests promotion of a staged sentence and its untrusted word/symbol dependencies.</summary>
        /// <param name="sentenceId">Non-empty GUID string.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string TrustSentenceSubgraph(string sentenceId) =>
            Trust(TrustCandidateKind.SentenceSubgraph, ParseId(sentenceId, nameof(sentenceId)));

        private static string Trust(TrustCandidateKind kind, Guid id)
        {
            TrustPromotionOutcome outcome = DictionaryTrustGate.Request(kind, id);
            var output = new StringBuilder();
            output.Append('[').Append(outcome.Status switch
            {
                TrustPromotionStatus.Promoted => "PROMOTED",
                TrustPromotionStatus.ConflictQuarantined => "CONFLICT",
                _ => "RETAINED",
            }).Append("][").Append(kind).Append(" id=").Append(id.ToString("D")).Append(']');
            if (outcome.Status == TrustPromotionStatus.Retained)
                output.Append(" reason=").Append(outcome.Reason);
            if (outcome.Status != TrustPromotionStatus.Retained)
                output.Append(" score=").Append(outcome.AgreementScore.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(outcome.Message))
                output.Append(' ').Append(outcome.Message);
            if (outcome.TrustedIds.Count > 0)
                output.Append(" trusted=").Append(string.Join(",", outcome.TrustedIds.Take(MaximumItems).Select(value => value.ToString("D"))));
            return output.ToString().Length <= MaximumOutputCharacters
                ? output.ToString()
                : output.ToString(0, MaximumOutputCharacters);
        }

        /// <summary>Stages one untrusted symbol with a trusted sense.</summary>
        /// <param name="symbolChar">Single character.</param>
        /// <param name="senseId">Trusted sense GUID.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string StageSymbol(char symbolChar, string senseId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid sense = RequireTrustedSense(core, ParseId(senseId, nameof(senseId)));
            SymbolBox candidate = core.GetNewSymbolBox(symbolChar, sense);
            Guid id = candidate.GetSymbolID();
            if (core.GetTrustedSymbolBox(id) is not null) return AlreadyTrusted("SYMBOL", id);
            SymbolBox? staged = core.FindUntrustedSymbolByIdentity(symbolChar, sense);
            if (staged is not null) id = staged.GetSymbolID();
            else if (!core.SetUntrustedSymbol(candidate)) return Refused("the symbol could not be staged");
            return $"[STAGED][SYMBOL id={id:D} char='{symbolChar}' sense={sense:D}]";
        }

        /// <summary>Stages one untrusted word from symbol GUIDs, a trusted sense, and a trusted usage.</summary>
        /// <param name="symbolIds">Comma-delimited symbol GUIDs; at most 64.</param>
        /// <param name="senseId">Trusted sense GUID.</param>
        /// <param name="usageId">Trusted usage GUID.</param>
        /// <param name="partOfSpeech">Part-of-speech value.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string StageWord(string symbolIds, string senseId, string usageId, PartOfSpeech partOfSpeech)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid sense = RequireTrustedSense(core, ParseId(senseId, nameof(senseId)));
            Guid usage = RequireTrustedUsage(core, ParseId(usageId, nameof(usageId)));
            List<Guid> symbols = ParseIds(symbolIds, nameof(symbolIds));
            foreach (Guid symbolId in symbols)
            {
                if (core.GetTrustedSymbolBox(symbolId) is null && core.GetUntrustedSymbolBox(symbolId) is null)
                    return Refused($"symbol {symbolId:D} does not exist");
            }
            WordBox candidate = core.GetNewWordBox(symbols, sense, usage, partOfSpeech);
            Guid id = candidate.GetWordID();
            if (core.GetTrustedWordBox(id) is not null) return AlreadyTrusted("WORD", id);
            WordBox? staged = core.FindUntrustedWordByIdentity(symbols, sense, usage, partOfSpeech);
            if (staged is not null) id = staged.GetWordID();
            else if (!core.SetUntrustedWord(candidate)) return Refused("the word could not be staged");
            return $"[STAGED][WORD id={id:D} sense={sense:D} usage={usage:D} pos={partOfSpeech}]";
        }

        /// <summary>Stages one untrusted sentence from word GUIDs and a trusted sense.</summary>
        /// <param name="wordIds">Comma-delimited word GUIDs; at most 64.</param>
        /// <param name="senseId">Trusted sense GUID.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string StageSentence(string wordIds, string senseId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid sense = RequireTrustedSense(core, ParseId(senseId, nameof(senseId)));
            List<Guid> words = ParseIds(wordIds, nameof(wordIds));
            foreach (Guid wordId in words)
            {
                if (core.GetTrustedWordBox(wordId) is null && core.GetUntrustedWordBox(wordId) is null)
                    return Refused($"word {wordId:D} does not exist");
            }
            SentenceBox candidate = core.GetNewSentenceBox(words, sense, checkUntrusted: true);
            Guid id = candidate.GetSentenceID();
            if (core.GetTrustedSentenceBox(id) is not null) return AlreadyTrusted("SENTENCE", id);
            if (core.GetUntrustedSentenceBox(id) is null && !core.SetUntrustedSentence(candidate))
                return Refused("the sentence could not be staged");
            return $"[STAGED][SENTENCE id={id:D} sense={sense:D}]";
        }

        /// <summary>Stages free text as untrusted symbols, words, and one sentence using a trusted sense.</summary>
        /// <param name="text">Text to tokenize and stage; at most 4,096 characters.</param>
        /// <param name="senseId">Trusted sense GUID.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string StageText(string text, string senseId)
        {
            ArgumentNullException.ThrowIfNull(text);
            if (string.IsNullOrWhiteSpace(text)) return Refused("the text is empty");
            if (text.Length > 4096) return Refused("the text exceeds 4,096 characters");
            LRD_Core core = LRD_Core.Instance;
            Guid sense = RequireTrustedSense(core, ParseId(senseId, nameof(senseId)));
            Guid sentenceId = ConversationCodec.StageText(text, sense);
            bool trusted = core.GetTrustedSentenceBox(sentenceId) is not null;
            return $"[{(trusted ? "TRUSTED" : "STAGED")}][SENTENCE id={sentenceId:D}] " +
                (trusted ? "an identical trusted sentence already exists" : "text staged as untrusted boxes");
        }

        /// <summary>Appends a trusted sentence to a trusted group.</summary>
        /// <param name="groupId">Trusted group GUID.</param>
        /// <param name="sentenceId">Trusted sentence GUID.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string AddSentenceToGroup(string groupId, string sentenceId)
        {
            Guid group = ParseId(groupId, nameof(groupId));
            Guid sentence = ParseId(sentenceId, nameof(sentenceId));
            return LRD_Core.Instance.AddSentenceToTrustedGroup(group, sentence)
                ? $"[ADDED][GROUP id={group:D}] sentence={sentence:D}"
                : Refused("the group or sentence is not trusted, or the membership already exists");
        }

        /// <summary>Appends a trusted group to a trusted source.</summary>
        /// <param name="sourceId">Trusted source GUID.</param>
        /// <param name="groupId">Trusted group GUID.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string AddGroupToSource(string sourceId, string groupId)
        {
            Guid source = ParseId(sourceId, nameof(sourceId));
            Guid group = ParseId(groupId, nameof(groupId));
            return LRD_Core.Instance.AddGroupToTrustedSource(source, group)
                ? $"[ADDED][SOURCE id={source:D}] group={group:D}"
                : Refused("the source or group is not trusted, or the membership already exists");
        }

        /// <summary>Rewrites the sense of a staged symbol.</summary>
        /// <param name="symbolId">Staged symbol GUID.</param>
        /// <param name="senseId">Trusted sense GUID.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string EditSymbolSense(string symbolId, string senseId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(symbolId, nameof(symbolId));
            Guid sense = RequireTrustedSense(core, ParseId(senseId, nameof(senseId)));
            return core.SetUntrustedSymbolSenseID(id, sense)
                ? $"[EDITED][SYMBOL id={id:D} sense={sense:D}]"
                : Refused("the symbol is not staged");
        }

        /// <summary>Replaces the classification fields of a staged word that still has placeholders.</summary>
        /// <param name="wordId">Staged word GUID.</param>
        /// <param name="senseId">Trusted sense GUID.</param>
        /// <param name="usageId">Trusted usage GUID.</param>
        /// <param name="partOfSpeech">Part-of-speech value.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string EditWordIdentity(string wordId, string senseId, string usageId, PartOfSpeech partOfSpeech)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(wordId, nameof(wordId));
            Guid sense = RequireTrustedSense(core, ParseId(senseId, nameof(senseId)));
            Guid usage = RequireTrustedUsage(core, ParseId(usageId, nameof(usageId)));
            return core.UpdateUntrustedWord(id, sense, usage, partOfSpeech)
                ? $"[EDITED][WORD id={id:D} sense={sense:D} usage={usage:D} pos={partOfSpeech}]"
                : Refused("the word is not staged or a non-placeholder field would change");
        }

        /// <summary>Replaces the ordered symbol sequence of a staged word.</summary>
        /// <param name="wordId">Staged word GUID.</param>
        /// <param name="symbolIds">Comma-delimited symbol GUIDs; at most 64.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string EditWordSymbols(string wordId, string symbolIds)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(wordId, nameof(wordId));
            List<Guid> symbols = ParseIds(symbolIds, nameof(symbolIds));
            return core.SetUntrustedWordSymbols(id, symbols)
                ? $"[EDITED][WORD id={id:D} symbols={symbols.Count}]"
                : Refused("the word is not staged");
        }

        /// <summary>Rewrites the usage of a staged word.</summary>
        /// <param name="wordId">Staged word GUID.</param>
        /// <param name="usageId">Trusted usage GUID.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string EditWordUsage(string wordId, string usageId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(wordId, nameof(wordId));
            Guid usage = RequireTrustedUsage(core, ParseId(usageId, nameof(usageId)));
            return core.SetUntrustedWordUsageID(id, usage)
                ? $"[EDITED][WORD id={id:D} usage={usage:D}]"
                : Refused("the word is not staged");
        }

        /// <summary>Rewrites the part of speech of a staged word.</summary>
        /// <param name="wordId">Staged word GUID.</param>
        /// <param name="partOfSpeech">Part-of-speech value.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string EditWordPartOfSpeech(string wordId, PartOfSpeech partOfSpeech)
        {
            Guid id = ParseId(wordId, nameof(wordId));
            if (!Enum.IsDefined(partOfSpeech)) return Refused("the part of speech is invalid");
            return LRD_Core.Instance.SetUntrustedWordPartOfSpeech(id, partOfSpeech)
                ? $"[EDITED][WORD id={id:D} pos={partOfSpeech}]"
                : Refused("the word is not staged");
        }

        /// <summary>Rewrites the sense of a staged sentence.</summary>
        /// <param name="sentenceId">Staged sentence GUID.</param>
        /// <param name="senseId">Trusted sense GUID.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string EditSentenceSense(string sentenceId, string senseId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(sentenceId, nameof(sentenceId));
            Guid sense = RequireTrustedSense(core, ParseId(senseId, nameof(senseId)));
            return core.SetUntrustedSentenceSenseID(id, sense)
                ? $"[EDITED][SENTENCE id={id:D} sense={sense:D}]"
                : Refused("the sentence is not staged or the identity would conflict");
        }

        /// <summary>Replaces the ordered word sequence of a staged sentence.</summary>
        /// <param name="sentenceId">Staged sentence GUID.</param>
        /// <param name="wordIds">Comma-delimited word GUIDs; at most 64.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string EditSentenceWords(string sentenceId, string wordIds)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(sentenceId, nameof(sentenceId));
            List<Guid> words = ParseIds(wordIds, nameof(wordIds));
            return core.SetUntrustedSentenceWords(id, words)
                ? $"[EDITED][SENTENCE id={id:D} words={words.Count}]"
                : Refused("the sentence is not staged or the identity would conflict");
        }

        /// <summary>Removes a staged untrusted symbol, word, or sentence.</summary>
        /// <param name="targetKind">Symbol, Word, or Sentence.</param>
        /// <param name="targetId">Staged target GUID.</param>
        [FunctionCapability(isDeterministic: false)]
        public static string RemoveStaged(NodeTargetKind targetKind, string targetId)
        {
            LRD_Core core = LRD_Core.Instance;
            Guid id = ParseId(targetId, nameof(targetId));
            bool removed = targetKind switch
            {
                NodeTargetKind.Symbol => core.RemoveUntrustedSymbol(id),
                NodeTargetKind.Word => core.RemoveUntrustedWord(id),
                NodeTargetKind.Sentence => core.RemoveUntrustedSentence(id),
                _ => false,
            };
            return removed
                ? $"[REMOVED][{targetKind} id={id:D}]"
                : Refused("only staged symbols, words, and sentences can be removed");
        }

        private static Guid RequireTrustedSense(LRD_Core core, Guid senseId)
        {
            if (senseId == LRD_Core.DefaultSenseId || core.GetTrustedSenseBox(senseId) is null)
                throw new ArgumentException("The sense must be trusted and must not be the default sense.", nameof(senseId));
            return senseId;
        }

        private static Guid RequireTrustedUsage(LRD_Core core, Guid usageId)
        {
            if (usageId == LRD_Core.DefaultUsageId || core.GetTrustedUsageBox(usageId) is null)
                throw new ArgumentException("The usage must be trusted and must not be the default usage.", nameof(usageId));
            return usageId;
        }

        private static List<Guid> ParseIds(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("At least one GUID is required.", parameterName);
            string[] parts = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0 || parts.Length > 64)
                throw new ArgumentException("Between 1 and 64 GUIDs are required.", parameterName);
            var ids = new List<Guid>(parts.Length);
            foreach (string part in parts)
            {
                if (!Guid.TryParse(part, out Guid id) || id == Guid.Empty)
                    throw new ArgumentException($"'{part}' is not a non-empty GUID.", parameterName);
                ids.Add(id);
            }
            return ids;
        }

        private static string AlreadyTrusted(string kind, Guid id) =>
            $"[TRUSTED][{kind} id={id:D}] an identical trusted identity already exists";

        private static string Refused(string reason) => "[REFUSED] " + reason;

        private static IEnumerable<Guid> StagedSymbolsBySense(LRD_Core core, Guid senseId)
        {
            foreach (Guid id in core.GetUntrustedSymbolIds(limit: MaximumStagedScan))
            {
                if (core.GetUntrustedSymbolBox(id)?.GetSenseID() == senseId) yield return id;
            }
        }

        private static IEnumerable<Guid> StagedWordsBySense(LRD_Core core, Guid senseId)
        {
            foreach (Guid id in core.GetUntrustedWordIds(limit: MaximumStagedScan))
            {
                if (core.GetUntrustedWordBox(id)?.GetSenseID() == senseId) yield return id;
            }
        }

        private static IEnumerable<Guid> StagedSentencesBySense(LRD_Core core, Guid senseId)
        {
            foreach (Guid id in core.GetUntrustedSentenceIds(limit: MaximumStagedScan))
            {
                if (core.GetUntrustedSentenceBox(id)?.GetSenseID() == senseId) yield return id;
            }
        }

        private static IEnumerable<Guid> StagedWordsByUsage(LRD_Core core, Guid usageId)
        {
            foreach (Guid id in core.GetUntrustedWordIds(limit: MaximumStagedScan))
            {
                if (core.GetUntrustedWordBox(id)?.GetUsageID() == usageId) yield return id;
            }
        }

        private static Guid ParseId(string value, string parameterName)
        {
            if (!Guid.TryParse(value, out Guid id) || id == Guid.Empty)
                throw new ArgumentException("A non-empty GUID is required.", parameterName);
            return id;
        }

        private static void AppendBounded(StringBuilder output, string value)
        {
            if (output.Length >= MaximumOutputCharacters) return;
            int remaining = MaximumOutputCharacters - output.Length;
            output.Append(value.Length <= remaining ? value : value[..remaining]);
        }
    }
}

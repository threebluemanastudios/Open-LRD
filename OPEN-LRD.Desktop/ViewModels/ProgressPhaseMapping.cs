using System;
using OPEN_LRD.Gcide_Importer;
using OPEN_LRD.Model_Importer;

namespace OPEN_LRD.Desktop.ViewModels
{
    /// <summary>Phase-weighted monotonic percentage helpers shared by Tools and Workbench view models.</summary>
    internal static class ProgressPhaseMapping
    {
        /// <summary>Maps an .a12 vocabulary import phase to a monotonic 0-100% value.</summary>
        internal static double A12VocabImportPercent(A12VocabImportPhase phase, int completed, int total)
        {
            (double start, double weight) = phase switch
            {
                A12VocabImportPhase.Provenance => (0.0, 5.0),
                A12VocabImportPhase.Symbols => (5.0, 5.0),
                A12VocabImportPhase.Tokens => (10.0, 45.0),
                A12VocabImportPhase.Merges => (55.0, 45.0),
                _ => (0.0, 0.0)
            };
            double fraction = total > 0 ? Math.Clamp((double)completed / total, 0.0, 1.0) : 0.0;
            return Math.Clamp(start + weight * fraction, 0.0, 100.0);
        }

        /// <summary>Maps a GCIDE cross-link phase to a monotonic 0-100% value.</summary>
        internal static double GcideCrossLinkPercent(GcideA12CrossLinkPhase phase, int completed, int total)
        {
            (double start, double weight) = phase switch
            {
                GcideA12CrossLinkPhase.Indexing => (0.0, 40.0),
                GcideA12CrossLinkPhase.LexicalLinks => (40.0, 30.0),
                GcideA12CrossLinkPhase.SubwordLinks => (70.0, 30.0),
                _ => (0.0, 0.0)
            };
            double fraction = total > 0 ? Math.Clamp((double)completed / total, 0.0, 1.0) : 0.0;
            return Math.Clamp(start + weight * fraction, 0.0, 100.0);
        }

        /// <summary>Maps an operation-local percentage into an absolute range.</summary>
        internal static double Scale(double localPercent, double startPercent, double endPercent) =>
            Math.Clamp(startPercent + (endPercent - startPercent) * Math.Clamp(localPercent, 0.0, 100.0) / 100.0,
                startPercent, endPercent);
    }
}

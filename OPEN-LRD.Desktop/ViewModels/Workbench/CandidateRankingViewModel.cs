using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;

namespace OPEN_LRD.Desktop.ViewModels.Workbench
{
    /// <summary>
    /// ViewModel for managing ranked semantic candidates and graph path matches.
    /// </summary>
    public class CandidateRankingViewModel : ObservableObject
    {
        private readonly List<CandidateDisplayRow> allCandidates = new();
        private CandidateDisplayRow? selectedCandidate;
        private double minConfidenceFilter;

        /// <summary>Gets the collection of candidates currently displayed in the grid.</summary>
        public ObservableCollection<CandidateDisplayRow> Candidates { get; } = new();

        /// <summary>Gets or sets the selected candidate row.</summary>
        public CandidateDisplayRow? SelectedCandidate
        {
            get => selectedCandidate;
            set => SetProperty(ref selectedCandidate, value);
        }

        /// <summary>Gets or sets the minimum confidence filter threshold [0, 1].</summary>
        public double MinConfidenceFilter
        {
            get => minConfidenceFilter;
            set
            {
                if (SetProperty(ref minConfidenceFilter, value))
                {
                    ApplyFilter();
                }
            }
        }

        /// <summary>Populates candidate results and applies current filters.</summary>
        public void SetCandidates(IEnumerable<CandidateDisplayRow> candidates)
        {
            allCandidates.Clear();
            allCandidates.AddRange(candidates);
            ApplyFilter();
        }

        /// <summary>Clears all candidate records.</summary>
        public void Clear()
        {
            allCandidates.Clear();
            Candidates.Clear();
            SelectedCandidate = null;
        }

        private void ApplyFilter()
        {
            Candidates.Clear();
            foreach (var candidate in allCandidates.Where(c => c.Confidence >= MinConfidenceFilter).OrderByDescending(c => c.PathScore))
            {
                Candidates.Add(candidate);
            }

            SelectedCandidate = Candidates.FirstOrDefault();
        }
    }
}

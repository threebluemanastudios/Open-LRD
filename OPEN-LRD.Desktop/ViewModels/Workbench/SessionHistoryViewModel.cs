using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;

namespace OPEN_LRD.Desktop.ViewModels.Workbench
{
    /// <summary>
    /// ViewModel for managing multi-turn conversational session history.
    /// </summary>
    public class SessionHistoryViewModel : ObservableObject
    {
        private TurnDisplayRow? selectedTurn;
        private Guid? activeConversationId;

        /// <summary>Gets the collection of conversation turns.</summary>
        public ObservableCollection<TurnDisplayRow> Turns { get; } = new();

        /// <summary>Gets or sets the selected turn record.</summary>
        public TurnDisplayRow? SelectedTurn
        {
            get => selectedTurn;
            set => SetProperty(ref selectedTurn, value);
        }

        /// <summary>Gets or sets the current conversation GUID identifier.</summary>
        public Guid? ActiveConversationId
        {
            get => activeConversationId;
            set => SetProperty(ref activeConversationId, value);
        }

        /// <summary>Appends a new turn to the conversation history.</summary>
        public void AddTurn(TurnDisplayRow turn)
        {
            Turns.Add(turn);
            SelectedTurn = turn;
        }

        /// <summary>Appends a range of turns.</summary>
        public void AddTurns(IEnumerable<TurnDisplayRow> newTurns)
        {
            foreach (var turn in newTurns)
            {
                Turns.Add(turn);
            }
            if (Turns.Count > 0)
            {
                SelectedTurn = Turns[^1];
            }
        }

        /// <summary>Clears the conversational turn history.</summary>
        public void Clear()
        {
            Turns.Clear();
            SelectedTurn = null;
            ActiveConversationId = null;
        }
    }
}

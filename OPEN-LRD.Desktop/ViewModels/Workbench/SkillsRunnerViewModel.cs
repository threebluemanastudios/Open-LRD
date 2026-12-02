using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OPEN_LRD.Desktop.Models;
using OPEN_LRD.Desktop.Mvvm;
using OPEN_LRD.Desktop.Services;

namespace OPEN_LRD.Desktop.ViewModels.Workbench
{
    /// <summary>Editable parameter slot for a selected MathFunctionDispatcher skill.</summary>
    public class SkillParameterSlotViewModel : ObservableObject
    {
        private string rawValue = "0";
        private string unitTitle = string.Empty;

        /// <summary>Gets the parameter slot name.</summary>
        public string Name { get; }

        /// <summary>Gets the parameter runtime type name.</summary>
        public string TypeName { get; }

        /// <summary>Gets or sets the raw user-entered parameter value.</summary>
        public string RawValue
        {
            get => rawValue;
            set => SetProperty(ref rawValue, value);
        }

        /// <summary>Gets or sets the optional SI/customary unit title.</summary>
        public string UnitTitle
        {
            get => unitTitle;
            set => SetProperty(ref unitTitle, value);
        }

        /// <summary>Creates a new skill parameter slot.</summary>
        public SkillParameterSlotViewModel(string name, string typeName)
        {
            Name = name;
            TypeName = typeName;
            rawValue = typeName == "string" ? string.Empty : (typeName == "bool" ? "false" : "1");
        }
    }

    /// <summary>
    /// ViewModel for Capability 2: ExpressionParser / SymbolicSkills evaluation and MathFunctionDispatcher execution.
    /// </summary>
    public class SkillsRunnerViewModel : ObservableObject
    {
        private readonly ICoreEngineService engineService;
        private readonly IDialogService dialogService;
        private readonly IDispatcherService dispatcherService;
        private readonly IReadOnlyList<SkillCapabilityDto> allCapabilities;

        private string selectedSymbolicOp = "Evaluate";
        private string expressionText = "sin(pi / 2) + 3 * x^2";
        private string variableName = "x";
        private string numericValueText = "2";
        private string derivativeOrderText = "1";
        private string expressionOutput = string.Empty;

        private string capabilityFilter = string.Empty;
        private SkillCapabilityDto? selectedCapability;
        private string expectedUnit = string.Empty;
        private bool stageFunctionBox;
        private bool promoteTrusted;
        private string dispatchOutput = string.Empty;
        private bool isBusy;

        /// <summary>Callback invoked when an expression or skill produces an output summary.</summary>
        public Action<string, string>? OnSummaryProduced { get; set; }

        /// <summary>Gets supported symbolic calculus/algebra operations.</summary>
        public ObservableCollection<string> SymbolicOperations { get; } = new()
        {
            "Evaluate", "Simplify", "Expand", "Factor", "Substitute", "Differentiate", "Integrate", "Coefficients"
        };

        /// <summary>Gets filtered MathFunctionDispatcher capabilities.</summary>
        public ObservableCollection<SkillCapabilityDto> FilteredCapabilities { get; } = new();

        /// <summary>Gets editable parameter slots for the selected capability.</summary>
        public ObservableCollection<SkillParameterSlotViewModel> ParameterSlots { get; } = new();

        /// <summary>Gets or sets the chosen symbolic operation.</summary>
        public string SelectedSymbolicOp
        {
            get => selectedSymbolicOp;
            set => SetProperty(ref selectedSymbolicOp, value);
        }

        /// <summary>Gets or sets the expression input string.</summary>
        public string ExpressionText
        {
            get => expressionText;
            set
            {
                if (SetProperty(ref expressionText, value))
                {
                    EvaluateExpressionCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets or sets the symbolic variable identifier.</summary>
        public string VariableName
        {
            get => variableName;
            set => SetProperty(ref variableName, value);
        }

        /// <summary>Gets or sets the numeric substitution/evaluation value.</summary>
        public string NumericValueText
        {
            get => numericValueText;
            set => SetProperty(ref numericValueText, value);
        }

        /// <summary>Gets or sets the derivative order [1..8].</summary>
        public string DerivativeOrderText
        {
            get => derivativeOrderText;
            set => SetProperty(ref derivativeOrderText, value);
        }

        /// <summary>Gets the formatted symbolic evaluation result.</summary>
        public string ExpressionOutput
        {
            get => expressionOutput;
            private set => SetProperty(ref expressionOutput, value);
        }

        /// <summary>Gets or sets the search filter over registered skill capabilities.</summary>
        public string CapabilityFilter
        {
            get => capabilityFilter;
            set
            {
                if (SetProperty(ref capabilityFilter, value))
                {
                    ApplyCapabilityFilter();
                }
            }
        }

        /// <summary>Gets or sets the currently selected dispatchable function.</summary>
        public SkillCapabilityDto? SelectedCapability
        {
            get => selectedCapability;
            set
            {
                if (SetProperty(ref selectedCapability, value))
                {
                    RebuildParameterSlots();
                    DispatchSkillCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets or sets optional expected output unit title.</summary>
        public string ExpectedUnit
        {
            get => expectedUnit;
            set => SetProperty(ref expectedUnit, value);
        }

        /// <summary>Gets or sets whether to stage the dispatched FunctionBox in Core.</summary>
        public bool StageFunctionBox
        {
            get => stageFunctionBox;
            set => SetProperty(ref stageFunctionBox, value);
        }

        /// <summary>Gets or sets whether to promote the staged FunctionBox to Trusted.</summary>
        public bool PromoteTrusted
        {
            get => promoteTrusted;
            set => SetProperty(ref promoteTrusted, value);
        }

        /// <summary>Gets the formatted output of the last skill dispatch.</summary>
        public string DispatchOutput
        {
            get => dispatchOutput;
            private set => SetProperty(ref dispatchOutput, value);
        }

        /// <summary>Gets whether an evaluation or dispatch is running.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set
            {
                if (SetProperty(ref isBusy, value))
                {
                    EvaluateExpressionCommand.RaiseCanExecuteChanged();
                    DispatchSkillCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>Gets the command to evaluate the symbolic expression.</summary>
        public AsyncRelayCommand EvaluateExpressionCommand { get; }

        /// <summary>Gets the command to dispatch the selected MathFunctionDispatcher function.</summary>
        public AsyncRelayCommand DispatchSkillCommand { get; }

        /// <summary>Creates a new <see cref="SkillsRunnerViewModel"/>.</summary>
        public SkillsRunnerViewModel(
            ICoreEngineService engineService,
            IDialogService dialogService,
            IDispatcherService dispatcherService)
        {
            this.engineService = engineService ?? throw new ArgumentNullException(nameof(engineService));
            this.dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            this.dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));

            allCapabilities = engineService.GetSkillCapabilities();

            EvaluateExpressionCommand = new AsyncRelayCommand(EvaluateExpressionAsync, () => !string.IsNullOrWhiteSpace(ExpressionText) && !IsBusy);
            DispatchSkillCommand = new AsyncRelayCommand(DispatchSkillAsync, () => SelectedCapability is not null && !IsBusy);

            ApplyCapabilityFilter();
        }

        private void ApplyCapabilityFilter()
        {
            FilteredCapabilities.Clear();
            string f = CapabilityFilter?.Trim() ?? string.Empty;
            var matches = string.IsNullOrEmpty(f)
                ? allCapabilities.Take(250)
                : allCapabilities.Where(c => c.FunctionKey.Contains(f, StringComparison.OrdinalIgnoreCase)).Take(250);

            foreach (var cap in matches)
            {
                FilteredCapabilities.Add(cap);
            }

            SelectedCapability = FilteredCapabilities.FirstOrDefault();
        }

        private void RebuildParameterSlots()
        {
            ParameterSlots.Clear();
            if (SelectedCapability is null) return;
            for (int i = 0; i < SelectedCapability.ParameterTypes.Count; i++)
            {
                ParameterSlots.Add(new SkillParameterSlotViewModel($"arg{i}", SelectedCapability.ParameterTypes[i]));
            }
        }

        private async Task EvaluateExpressionAsync(CancellationToken cancellationToken)
        {
            if (!double.TryParse(NumericValueText, NumberStyles.Float, CultureInfo.InvariantCulture, out double numVal) || !double.IsFinite(numVal))
            {
                ExpressionOutput = "Numeric value must be finite.";
                return;
            }
            if (!int.TryParse(DerivativeOrderText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int order) || order < 1 || order > 8)
            {
                ExpressionOutput = "Derivative order must be 1..8.";
                return;
            }

            IsBusy = true;
            try
            {
                string res = await engineService.EvaluateExpressionAsync(
                    SelectedSymbolicOp,
                    ExpressionText,
                    string.IsNullOrWhiteSpace(VariableName) ? "x" : VariableName.Trim(),
                    numVal,
                    order,
                    cancellationToken);

                ExpressionOutput = res;
                OnSummaryProduced?.Invoke(res, $"{SelectedSymbolicOp}({ExpressionText}) => {res}");
            }
            catch (Exception ex)
            {
                ExpressionOutput = $"Error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task DispatchSkillAsync(CancellationToken cancellationToken)
        {
            if (SelectedCapability is null) return;

            IsBusy = true;
            try
            {
                var args = ParameterSlots
                    .Select(s => new SkillArgumentDto(s.Name, s.TypeName, s.RawValue, string.IsNullOrWhiteSpace(s.UnitTitle) ? null : s.UnitTitle))
                    .ToArray();

                var outcome = await engineService.DispatchSkillFunctionAsync(
                    SelectedCapability.FunctionKey,
                    args,
                    string.IsNullOrWhiteSpace(ExpectedUnit) ? null : ExpectedUnit,
                    StageFunctionBox,
                    PromoteTrusted,
                    cancellationToken);

                string unitSuffix = !string.IsNullOrEmpty(outcome.UnitTitle) ? $" {outcome.UnitTitle}" : string.Empty;
                string stageNote = outcome.StagedFunctionId.HasValue
                    ? $" | FunctionBox {outcome.StagedFunctionId} ({(outcome.PromotedTrusted ? "Trusted" : "Staged Untrusted")})"
                    : string.Empty;

                DispatchOutput = $"{outcome.FormattedValue}{unitSuffix} ({outcome.ResultType}, Verified={outcome.VerificationPassed}){stageNote}";
                OnSummaryProduced?.Invoke($"{outcome.FormattedValue}{unitSuffix}", $"{outcome.FunctionKey} => {DispatchOutput}");
            }
            catch (Exception ex)
            {
                DispatchOutput = $"Dispatch error: {ex.Message}";
                dialogService.ShowError(DispatchOutput);
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}

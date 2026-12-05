using System;

namespace OPEN_LRD.Reasoning.Training
{
    /// <summary>
    /// Decoupled-weight-decay AdamW in fp64 (C10 Step 4d). One instance updates one parameter vector;
    /// the first and second moments are kept so a sidecar checkpoint can resume the optimizer state.
    /// </summary>
    internal sealed class AdamW
    {
        private readonly double[] firstMoment;
        private readonly double[] secondMoment;
        private readonly double beta1;
        private readonly double beta2;
        private readonly double epsilon;

        /// <summary>Creates an optimizer for a parameter count.</summary>
        public AdamW(int parameterCount, double learningRate, double beta1 = 0.9, double beta2 = 0.999,
            double weightDecay = 0.01, double epsilon = 1e-8)
        {
            if (parameterCount < 1) throw new ArgumentOutOfRangeException(nameof(parameterCount));
            if (!(learningRate > 0) || !double.IsFinite(learningRate)) throw new ArgumentOutOfRangeException(nameof(learningRate));
            if (!(beta1 >= 0 && beta1 < 1)) throw new ArgumentOutOfRangeException(nameof(beta1));
            if (!(beta2 >= 0 && beta2 < 1)) throw new ArgumentOutOfRangeException(nameof(beta2));
            if (!(weightDecay >= 0) || !double.IsFinite(weightDecay)) throw new ArgumentOutOfRangeException(nameof(weightDecay));
            if (!(epsilon > 0) || !double.IsFinite(epsilon)) throw new ArgumentOutOfRangeException(nameof(epsilon));
            ParameterCount = parameterCount;
            LearningRate = learningRate;
            this.beta1 = beta1;
            this.beta2 = beta2;
            WeightDecay = weightDecay;
            this.epsilon = epsilon;
            firstMoment = new double[parameterCount];
            secondMoment = new double[parameterCount];
        }

        /// <summary>Number of parameters this optimizer updates.</summary>
        public int ParameterCount { get; }

        /// <summary>Current learning rate (adjustable for a sweep without losing moments).</summary>
        public double LearningRate { get; set; }

        /// <summary>Decoupled weight-decay coefficient.</summary>
        public double WeightDecay { get; }

        /// <summary>Completed update steps.</summary>
        public int StepCount { get; private set; }

        /// <summary>Applies one AdamW update to <paramref name="parameters"/> using <paramref name="gradients"/>.</summary>
        public void Step(Span<double> parameters, ReadOnlySpan<double> gradients)
        {
            if (parameters.Length != ParameterCount) throw new ArgumentException("Parameter count mismatch.", nameof(parameters));
            if (gradients.Length != ParameterCount) throw new ArgumentException("Gradient count mismatch.", nameof(gradients));
            StepCount++;
            double correction1 = 1.0 - Math.Pow(beta1, StepCount);
            double correction2 = 1.0 - Math.Pow(beta2, StepCount);
            double learningRate = LearningRate;
            for (int i = 0; i < ParameterCount; i++)
            {
                double gradient = gradients[i];
                if (!double.IsFinite(gradient)) throw new ArgumentException($"Gradient {i} is not finite.", nameof(gradients));
                double moment = beta1 * firstMoment[i] + (1.0 - beta1) * gradient;
                double variance = beta2 * secondMoment[i] + (1.0 - beta2) * gradient * gradient;
                firstMoment[i] = moment;
                secondMoment[i] = variance;
                double mHat = moment / correction1;
                double vHat = variance / correction2;
                double value = parameters[i];
                value -= learningRate * WeightDecay * value;
                value -= learningRate * mHat / (Math.Sqrt(vHat) + epsilon);
                parameters[i] = value;
            }
        }

        /// <summary>Clears moments and the step count so a new run starts from a clean state.</summary>
        public void Reset()
        {
            Array.Clear(firstMoment);
            Array.Clear(secondMoment);
            StepCount = 0;
        }

        /// <summary>Copies the moments out for a checkpoint.</summary>
        public void CopyMoments(Span<double> first, Span<double> second)
        {
            if (first.Length < ParameterCount || second.Length < ParameterCount)
                throw new ArgumentException("Moment destination is too short.");
            firstMoment.AsSpan().CopyTo(first);
            secondMoment.AsSpan().CopyTo(second);
        }

        /// <summary>Restores moments and the step count from a checkpoint.</summary>
        public void RestoreMoments(ReadOnlySpan<double> first, ReadOnlySpan<double> second, int stepCount)
        {
            if (first.Length != ParameterCount || second.Length != ParameterCount)
                throw new ArgumentException("Moment source length mismatch.");
            if (stepCount < 0) throw new ArgumentOutOfRangeException(nameof(stepCount));
            first.CopyTo(firstMoment);
            second.CopyTo(secondMoment);
            StepCount = stepCount;
        }
    }
}

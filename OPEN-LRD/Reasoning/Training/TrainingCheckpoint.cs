using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OPEN_LRD.Reasoning.Training
{
    /// <summary>Optimizer and run-position checkpoint for resumable C10 training.</summary>
    internal sealed class TrainingCheckpoint
    {
        private const uint Version = 1;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("LRDTCKPT");

        /// <summary>Base weight-file SHA-256 this checkpoint is bound to.</summary>
        public string BaseSha256 { get; init; } = string.Empty;

        /// <summary>SHA-256 of the model configuration and adapter shape.</summary>
        public string ConfigSha256 { get; init; } = string.Empty;

        /// <summary>Training seed.</summary>
        public int Seed { get; init; }

        /// <summary>Next epoch to run.</summary>
        public int Epoch { get; init; }

        /// <summary>Completed optimizer steps.</summary>
        public int StepCount { get; init; }

        /// <summary>Adapter rank.</summary>
        public int Rank { get; init; }

        /// <summary>Adapter alpha.</summary>
        public double Alpha { get; init; }

        /// <summary>Learning rate recorded for this run.</summary>
        public double LearningRate { get; init; }

        /// <summary>AdamW first moments in flat A-then-B order.</summary>
        public double[] FirstMoments { get; init; } = Array.Empty<double>();

        /// <summary>AdamW second moments in flat A-then-B order.</summary>
        public double[] SecondMoments { get; init; } = Array.Empty<double>();

        /// <summary>Writes the checkpoint atomically with a JSON header, float32 moment blobs, and a SHA-256 trailer.</summary>
        public void Write(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            Validate();
            var header = new CheckpointHeader
            {
                BaseSha256 = BaseSha256,
                ConfigSha256 = ConfigSha256,
                Seed = Seed,
                Epoch = Epoch,
                StepCount = StepCount,
                Rank = Rank,
                Alpha = Alpha,
                LearningRate = LearningRate,
                MomentCount = FirstMoments.Length,
            };
            byte[] headerBytes = JsonSerializer.SerializeToUtf8Bytes(header);
            using var bodyStream = new MemoryStream();
            using (var writer = new BinaryWriter(bodyStream, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(Magic);
                writer.Write(Version);
                writer.Write(headerBytes.Length);
                writer.Write(headerBytes);
                foreach (double value in FirstMoments) writer.Write((float)value);
                foreach (double value in SecondMoments) writer.Write((float)value);
            }

            byte[] body = bodyStream.ToArray();
            byte[] hash = SHA256.HashData(body);
            string temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(body);
                    stream.Write(hash);
                }
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        /// <summary>Reads and verifies a checkpoint.</summary>
        public static TrainingCheckpoint Read(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < Magic.Length + sizeof(uint) + sizeof(int) + 32)
                throw new InvalidDataException("Training checkpoint is too short.");
            byte[] body = bytes.AsSpan(0, bytes.Length - 32).ToArray();
            byte[] storedHash = bytes.AsSpan(bytes.Length - 32).ToArray();
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(body), storedHash))
                throw new InvalidDataException("Training checkpoint checksum does not match its contents.");

            using var stream = new MemoryStream(body, writable: false);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            byte[] magic = reader.ReadBytes(Magic.Length);
            if (!magic.AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("Not a training checkpoint.");
            if (reader.ReadUInt32() != Version) throw new InvalidDataException("Unsupported training checkpoint version.");
            int headerLength = reader.ReadInt32();
            if (headerLength <= 0 || headerLength > stream.Length - stream.Position)
                throw new InvalidDataException("Training checkpoint header length is invalid.");
            CheckpointHeader? header = JsonSerializer.Deserialize<CheckpointHeader>(reader.ReadBytes(headerLength));
            if (header is null) throw new InvalidDataException("Training checkpoint header is empty.");
            if (header.MomentCount < 0) throw new InvalidDataException("Training checkpoint moment count cannot be negative.");
            if (stream.Length - stream.Position != (long)header.MomentCount * sizeof(float) * 2)
                throw new InvalidDataException("Training checkpoint moment payload length is invalid.");
            var first = new double[header.MomentCount];
            var second = new double[header.MomentCount];
            for (int i = 0; i < header.MomentCount; i++) first[i] = reader.ReadSingle();
            for (int i = 0; i < header.MomentCount; i++) second[i] = reader.ReadSingle();
            return new TrainingCheckpoint
            {
                BaseSha256 = header.BaseSha256,
                ConfigSha256 = header.ConfigSha256,
                Seed = header.Seed,
                Epoch = header.Epoch,
                StepCount = header.StepCount,
                Rank = header.Rank,
                Alpha = header.Alpha,
                LearningRate = header.LearningRate,
                FirstMoments = first,
                SecondMoments = second,
            };
        }

        private void Validate()
        {
            if (BaseSha256.Length != 64 || !IsLowerHex(BaseSha256))
                throw new InvalidOperationException("Checkpoint base SHA-256 must be 64 lowercase hex characters.");
            if (ConfigSha256.Length != 64 || !IsLowerHex(ConfigSha256))
                throw new InvalidOperationException("Checkpoint config SHA-256 must be 64 lowercase hex characters.");
            if (Seed < 0) throw new InvalidOperationException("Checkpoint seed cannot be negative.");
            if (Epoch < 0) throw new InvalidOperationException("Checkpoint epoch cannot be negative.");
            if (StepCount < 0) throw new InvalidOperationException("Checkpoint step count cannot be negative.");
            if (Rank < 1 || Rank > 64) throw new InvalidOperationException("Checkpoint rank must be 1 to 64.");
            if (!double.IsFinite(Alpha) || Alpha <= 0) throw new InvalidOperationException("Checkpoint alpha must be finite and positive.");
            if (!double.IsFinite(LearningRate) || LearningRate <= 0) throw new InvalidOperationException("Checkpoint learning rate must be finite and positive.");
            if (FirstMoments.Length != SecondMoments.Length)
                throw new InvalidOperationException("Checkpoint AdamW moment arrays must have equal length.");
        }

        private static bool IsLowerHex(string value)
        {
            foreach (char c in value)
                if (c is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')) return false;
            return true;
        }

        private sealed class CheckpointHeader
        {
            public string BaseSha256 { get; set; } = string.Empty;
            public string ConfigSha256 { get; set; } = string.Empty;
            public int Seed { get; set; }
            public int Epoch { get; set; }
            public int StepCount { get; set; }
            public int Rank { get; set; }
            public double Alpha { get; set; }
            public double LearningRate { get; set; }
            public int MomentCount { get; set; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RobloxFiles;
using RobloxFiles.DataTypes;

namespace Source2Roblox.Util
{
    internal sealed class RobloxAssetBindingSession
    {
        private sealed class PendingBinding
        {
            public string LocalPath { get; init; }
            public string AssetType { get; init; }
            public Property Target { get; init; }
            public Task<string> Upload { get; init; }
            public string AssetId { get; set; }
        }

        private readonly List<PendingBinding> bindings = new List<PendingBinding>();

        public void Schedule(string localPath, string assetType, Property target, Task<string> upload)
        {
            if (target == null)
                throw new InvalidOperationException($"The target property for {localPath} was not found.");

            bindings.Add(new PendingBinding
            {
                LocalPath = localPath,
                AssetType = assetType,
                Target = target,
                Upload = upload
            });
        }

        public void Complete()
        {
            if (bindings.Count == 0)
                return;

            int completed = 0;
            int lastReported = 0;
            var failures = new List<RobloxAssetUploadFailure>();

            Program.Emit("progress", "Uploading Roblox assets.", new
            {
                phase = "uploads",
                current = completed,
                total = bindings.Count
            });

            foreach (PendingBinding binding in bindings)
            {
                try
                {
                    string assetId = binding.Upload.GetAwaiter().GetResult();
                    binding.AssetId = RobloxAssetResolver.RequireUploadedAssetId(assetId, binding.LocalPath);
                }
                catch (Exception error)
                {
                    failures.Add(new RobloxAssetUploadFailure
                    {
                        LocalPath = binding.LocalPath,
                        AssetType = binding.AssetType,
                        Error = error
                    });
                }

                completed++;
                if (completed == bindings.Count || completed - lastReported >= Math.Max(1, bindings.Count / 20))
                {
                    lastReported = completed;
                    Program.Emit("progress", "Uploading Roblox assets.", new
                    {
                        phase = "uploads",
                        current = completed,
                        total = bindings.Count
                    });
                }
            }

            if (failures.Count > 0)
            {
                RobloxAssetUploadFailure first = failures[0];
                Program.Emit("warning",
                    $"Skipped {failures.Count} Roblox asset upload(s); the map will continue without them.",
                    new
                    {
                        phase = "uploads",
                        path = first.LocalPath,
                        failures = failures.Select(failure => new
                        {
                            path = failure.LocalPath,
                            assetType = failure.AssetType,
                            phase = failure.Phase,
                            message = Program.Redact(failure.Error.Message)
                        }).ToArray()
                    });
            }

            foreach (PendingBinding binding in SuccessfulBindings())
            {
                SetPropertyValue(binding.Target, binding.AssetId);

                if (!string.Equals(GetPropertyValue(binding.Target), binding.AssetId, StringComparison.OrdinalIgnoreCase))
                    throw Failure(binding, "binding", $"Failed to assign {binding.Target.Name}.");
            }
        }

        public void SaveVerified(RobloxFile file, string outputPath)
        {
            Complete();
            string outputDirectory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDirectory))
                Directory.CreateDirectory(outputDirectory);

            string temporaryPath = outputPath + ".s2r.tmp";
            File.Delete(temporaryPath);

            try
            {
                file.Save(temporaryPath);
                RobloxFile reopened = RobloxFile.Open(temporaryPath);
                var reopenedInstances = reopened.GetDescendants()
                    .Where(instance => !string.IsNullOrEmpty(instance.Referent))
                    .GroupBy(instance => instance.Referent)
                    .ToDictionary(group => group.Key, group => group.First());

                foreach (PendingBinding binding in SuccessfulBindings())
                {
                    string referent = binding.Target.Object?.Referent;
                    if (string.IsNullOrEmpty(referent) || !reopenedInstances.TryGetValue(referent, out Instance instance))
                        throw Failure(binding, "verification", "Could not find the serialized target.");

                    Property property = instance.GetProperty(binding.Target.Name);
                    string serializedValue = GetPropertyValue(property);

                    if (!string.Equals(serializedValue, binding.AssetId, StringComparison.OrdinalIgnoreCase))
                        throw Failure(binding, "verification",
                            $"Serialized property {instance.ClassName}.{binding.Target.Name} did not retain its uploaded asset id.");
                }

                File.Move(temporaryPath, outputPath, true);
            }
            catch
            {
                File.Delete(temporaryPath);
                throw;
            }
        }

        private IEnumerable<PendingBinding> SuccessfulBindings()
        {
            return bindings.Where(binding => !string.IsNullOrWhiteSpace(binding.AssetId));
        }

        private static RobloxAssetBindingException Failure(PendingBinding binding, string phase, string message)
        {
            return new RobloxAssetBindingException(binding.LocalPath, binding.AssetType, phase,
                new InvalidDataException(message));
        }

        private static string GetPropertyValue(Property property)
        {
            if (property == null)
                return null;

            object value = property.Value;
            if (value is Content content)
                return content.SourceType == RobloxFiles.Enums.ContentSourceType.Uri ? content.Uri : null;
            if (value is ContentId contentId)
                return contentId.Url;

            return value as string;
        }

        private static void SetPropertyValue(Property property, string value)
        {
            object current = property.Value;
            if (current is Content)
                property.Value = new Content(value);
            else if (current is ContentId)
                property.Value = new ContentId(value);
            else
                property.Value = value;
        }
    }
}

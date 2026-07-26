using System;
using System.Collections.Generic;
using System.Linq;

namespace Source2Roblox.Util
{
    internal sealed class RobloxAssetUploadFailure
    {
        public string LocalPath { get; init; }
        public string AssetType { get; init; }
        public string Phase { get; init; } = "uploads";
        public Exception Error { get; init; }
    }

    internal sealed class RobloxAssetBindingException : InvalidOperationException
    {
        public IReadOnlyList<RobloxAssetUploadFailure> Failures { get; }

        public RobloxAssetBindingException(IReadOnlyList<RobloxAssetUploadFailure> failures)
            : base(
                $"{failures.Count} Roblox asset upload(s) failed. " +
                string.Join(" ", failures.Select(failure =>
                    $"Failed during {failure.Phase} for {failure.AssetType.ToLowerInvariant()} {failure.LocalPath}: {failure.Error.Message}")),
                new AggregateException(failures.Select(failure => failure.Error)))
        {
            Failures = failures;
        }

        public RobloxAssetBindingException(string localPath, string assetType, string phase, Exception error)
            : this(new[] { new RobloxAssetUploadFailure
            {
                LocalPath = localPath,
                AssetType = assetType,
                Phase = phase,
                Error = error
            } })
        {
        }
    }
}

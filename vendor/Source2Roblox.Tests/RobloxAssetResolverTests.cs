using Newtonsoft.Json.Linq;
using RobloxFiles;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Source2Roblox.Util;
using Xunit;

namespace Source2Roblox.Tests;

public sealed class RobloxAssetResolverTests
{
    [Fact]
    public void CompletedUploadFailureStillWritesArtifactWithoutRejectedBinding()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(root, "result.rbxl");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "texture.png"), new byte[] { 1, 2, 3 });

        try
        {
            var uploader = new StubUploader((_, _, _) =>
                Task.FromException<string>(new InvalidOperationException("Roblox rejected the image.")));
            var resolver = new RobloxAssetResolver(root, uploader);
            var file = new BinaryRobloxFile();
            var surface = new SurfaceAppearance { Parent = file };

            resolver.BindTexture("texture.png", surface, "ColorMap");

            resolver.SaveVerified(file, output);

            Assert.True(File.Exists(output));
            SurfaceAppearance reopened = Assert.Single(
                RobloxFile.Open(output).GetDescendantsOfType<SurfaceAppearance>());
            Assert.DoesNotContain("rbxassetid://", reopened.ColorMap.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void SuccessfulBindingsSurviveArtifactRoundTrip()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(root, "result.rbxl");
        Directory.CreateDirectory(root);

        var assetIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["color.png"] = "rbxassetid://101",
            ["normal.png"] = "rbxassetid://102",
            ["roughness.png"] = "rbxassetid://103",
            ["metalness.png"] = "rbxassetid://104",
            ["mesh.mesh"] = "rbxassetid://105"
        };

        foreach (string fileName in assetIds.Keys)
            File.WriteAllBytes(Path.Combine(root, fileName), new byte[] { 1, 2, 3 });

        try
        {
            var uploader = new StubUploader((filePath, _, _) =>
                Task.FromResult(assetIds[Path.GetFileName(filePath)]));
            var resolver = new RobloxAssetResolver(root, uploader);
            var file = new BinaryRobloxFile();
            var meshPart = new MeshPart { Parent = file };
            var surface = new SurfaceAppearance { Parent = meshPart };

            resolver.BindTexture("color.png", surface, "ColorMap");
            resolver.BindTexture("normal.png", surface, "NormalMap");
            resolver.BindTexture("roughness.png", surface, "RoughnessMap");
            resolver.BindTexture("metalness.png", surface, "MetalnessMap");
            resolver.BindMesh("mesh.mesh", meshPart, "MeshId");
            resolver.SaveVerified(file, output);

            RobloxFile reopened = RobloxFile.Open(output);
            SurfaceAppearance reopenedSurface = Assert.Single(reopened.GetDescendantsOfType<SurfaceAppearance>());
            MeshPart reopenedMesh = Assert.Single(reopened.GetDescendantsOfType<MeshPart>());

            Assert.Equal("rbxassetid://101", reopenedSurface.ColorMap.ToString());
            Assert.Equal("rbxassetid://102", reopenedSurface.NormalMap.ToString());
            Assert.Equal("rbxassetid://103", reopenedSurface.RoughnessMap.ToString());
            Assert.Equal("rbxassetid://104", reopenedSurface.MetalnessMap.ToString());
            Assert.Equal("rbxassetid://105", reopenedMesh.MeshId.ToString());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void MissingUploadFileStillWritesArtifactWithoutMissingBinding()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(root, "result.rbxl");
        Directory.CreateDirectory(root);

        try
        {
            var uploader = new StubUploader((_, _, _) => Task.FromResult("rbxassetid://201"));
            var resolver = new RobloxAssetResolver(root, uploader);
            var file = new BinaryRobloxFile();
            var surface = new SurfaceAppearance { Parent = file };

            resolver.BindTexture("missing.png", surface, "ColorMap");

            resolver.SaveVerified(file, output);

            Assert.True(File.Exists(output));
            SurfaceAppearance reopened = Assert.Single(
                RobloxFile.Open(output).GetDescendantsOfType<SurfaceAppearance>());
            Assert.DoesNotContain("rbxassetid://", reopened.ColorMap.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void SkyBindingsRequireWrittenFilesAndSurviveRoundTrip()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(root, "sky.rbxl");
        Directory.CreateDirectory(root);
        var sky = new Sky();
        string[] properties = sky.Properties
            .Where(pair => pair.Key.StartsWith("Skybox", StringComparison.Ordinal) && pair.Key != "SkyboxOrientation")
            .Select(pair => pair.Value.Name)
            .ToArray();
        Assert.Equal(6, properties.Length);

        try
        {
            for (int index = 0; index < properties.Length; index++)
                File.WriteAllBytes(Path.Combine(root, $"sky-{index}.png"), new byte[] { 1, 2, 3 });

            var uploader = new StubUploader((filePath, assetType, contentType) =>
            {
                Assert.True(File.Exists(filePath));
                Assert.Equal("Image", assetType);
                Assert.Equal("image/png", contentType);
                int index = int.Parse(Path.GetFileNameWithoutExtension(filePath).Substring(4));
                return Task.FromResult($"rbxassetid://{601 + index}");
            });
            var resolver = new RobloxAssetResolver(root, uploader);
            var file = new BinaryRobloxFile();
            sky.Parent = file;

            for (int index = 0; index < properties.Length; index++)
                resolver.BindTexture($"sky-{index}.png", sky.GetProperty(properties[index]));

            resolver.SaveVerified(file, output);
            Sky reopened = Assert.Single(RobloxFile.Open(output).GetDescendantsOfType<Sky>());
            for (int index = 0; index < properties.Length; index++)
                Assert.Equal($"rbxassetid://{601 + index}",
                    Assert.IsType<RobloxFiles.DataTypes.Content>(reopened.GetProperty(properties[index]).Value).Uri);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void InvalidUploadedAssetIdStillWritesArtifactWithoutInvalidBinding()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(root, "result.rbxl");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "texture.png"), new byte[] { 1, 2, 3 });

        try
        {
            var uploader = new StubUploader((_, _, _) => Task.FromResult("rbxassetid://texture.png"));
            var resolver = new RobloxAssetResolver(root, uploader);
            var file = new BinaryRobloxFile();
            var surface = new SurfaceAppearance { Parent = file };

            resolver.BindTexture("texture.png", surface, "ColorMap");

            resolver.SaveVerified(file, output);

            Assert.True(File.Exists(output));
            SurfaceAppearance reopened = Assert.Single(
                RobloxFile.Open(output).GetDescendantsOfType<SurfaceAppearance>());
            Assert.DoesNotContain("rbxassetid://", reopened.ColorMap.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task DelayedUploadFailureStillWritesArtifact()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(root, "result.rbxl");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "texture.png"), new byte[] { 1, 2, 3 });

        try
        {
            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var uploader = new StubUploader((_, _, _) => completion.Task);
            var resolver = new RobloxAssetResolver(root, uploader);
            var file = new BinaryRobloxFile();
            var surface = new SurfaceAppearance { Parent = file };
            resolver.BindTexture("texture.png", surface, "ColorMap");

            Task save = Task.Run(() => resolver.SaveVerified(file, output));
            await Task.Delay(25);
            Assert.False(save.IsCompleted);

            completion.SetException(new InvalidOperationException("Roblox rejected the image."));
            await save;
            Assert.True(File.Exists(output));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task DelayedUploadSuccessIsSerialized()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(root, "result.rbxl");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "texture.png"), new byte[] { 1, 2, 3 });

        try
        {
            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var uploader = new StubUploader((_, _, _) => completion.Task);
            var resolver = new RobloxAssetResolver(root, uploader);
            var file = new BinaryRobloxFile();
            var surface = new SurfaceAppearance { Parent = file };
            resolver.BindTexture("texture.png", surface, "ColorMap");

            Task save = Task.Run(() => resolver.SaveVerified(file, output));
            await Task.Delay(25);
            Assert.False(save.IsCompleted);

            completion.SetResult("rbxassetid://301");
            await save;

            SurfaceAppearance reopened = Assert.Single(
                RobloxFile.Open(output).GetDescendantsOfType<SurfaceAppearance>());
            Assert.Equal("rbxassetid://301", reopened.ColorMap.ToString());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FailedUploadReplacesExistingArtifactWithCompletedMap()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(root, "result.rbxl");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "texture.png"), new byte[] { 1, 2, 3 });
        File.WriteAllText(output, "existing artifact");

        try
        {
            var uploader = new StubUploader((_, _, _) =>
                Task.FromException<string>(new InvalidOperationException("Roblox rejected the image.")));
            var resolver = new RobloxAssetResolver(root, uploader);
            var file = new BinaryRobloxFile();
            var surface = new SurfaceAppearance { Parent = file };
            resolver.BindTexture("texture.png", surface, "ColorMap");

            resolver.SaveVerified(file, output);

            Assert.IsType<BinaryRobloxFile>(RobloxFile.Open(output));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task UploadSessionSettlesEveryTaskAndKeepsSuccessfulBindings()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(root, "result.rbxl");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "failed.png"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(root, "delayed.png"), new byte[] { 1, 2, 3 });

        try
        {
            var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var uploader = new StubUploader((filePath, _, _) =>
                Path.GetFileName(filePath) == "failed.png"
                    ? Task.FromException<string>(new InvalidOperationException("Roblox rejected the image."))
                    : delayed.Task);
            var resolver = new RobloxAssetResolver(root, uploader);
            var file = new BinaryRobloxFile();
            var surface = new SurfaceAppearance { Parent = file };
            resolver.BindTexture("failed.png", surface, "ColorMap");
            resolver.BindTexture("delayed.png", surface, "NormalMap");

            Task save = Task.Run(() => resolver.SaveVerified(file, output));
            await Task.Delay(25);
            Assert.False(save.IsCompleted);

            delayed.SetResult("rbxassetid://401");
            await save;

            SurfaceAppearance reopened = Assert.Single(
                RobloxFile.Open(output).GetDescendantsOfType<SurfaceAppearance>());
            Assert.DoesNotContain("rbxassetid://", reopened.ColorMap.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.Equal("rbxassetid://401", reopened.NormalMap.ToString());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void UnknownTargetPropertyDoesNotStartUpload()
    {
        string root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "texture.png"), new byte[] { 1, 2, 3 });

        try
        {
            bool uploadStarted = false;
            var uploader = new StubUploader((_, _, _) =>
            {
                uploadStarted = true;
                return Task.FromResult("rbxassetid://501");
            });
            var resolver = new RobloxAssetResolver(root, uploader);
            var surface = new SurfaceAppearance();

            Assert.ThrowsAny<InvalidOperationException>(() =>
                resolver.BindTexture("texture.png", surface, "MissingProperty"));
            Assert.False(uploadStarted);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void UploadedTexturesAreCreatedForOpenUse()
    {
        JObject request = JObject.Parse(RobloxAssetResolver.BuildCreationRequestJson(
            "Image",
            "railing_underground_mip0",
            "user",
            "1406234421"));

        Assert.Equal("openUse", request["creationContext"]?["assetPrivacy"]?.Value<string>());
    }

    [Fact]
    public void UploadedAssetsRejectLocalPaths()
    {
        Assert.Throws<InvalidOperationException>(() =>
            RobloxAssetResolver.RequireUploadedAssetId("rbxasset://source2roblox/materials/railing.png", "materials/railing.png"));
    }

    [Fact]
    public void ConversionErrorsRedactCredentials()
    {
        string previous = Program.RobloxApiKey;
        Program.RobloxApiKey = "private-key-value";
        try
        {
            string message = Program.Redact("x-api-key: private-key-value token=also-secret https://example.test/?api_key=query-secret");
            Assert.DoesNotContain("private-key-value", message);
            Assert.DoesNotContain("also-secret", message);
            Assert.DoesNotContain("query-secret", message);
            Assert.Contains("[REDACTED]", message);
        }
        finally
        {
            Program.RobloxApiKey = previous;
        }
    }

    private sealed class StubUploader : IRobloxAssetUploader
    {
        private readonly Func<string, string, string, Task<string>> upload;

        public StubUploader(Func<string, string, string, Task<string>> upload)
        {
            this.upload = upload;
        }

        public Task<string> UploadAsync(string filePath, string assetType, string contentType)
        {
            return upload(filePath, assetType, contentType);
        }
    }
}

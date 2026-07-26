using System.Threading.Tasks;

namespace Source2Roblox.Util
{
    internal interface IRobloxAssetUploader
    {
        Task<string> UploadAsync(string filePath, string assetType, string contentType);
    }
}

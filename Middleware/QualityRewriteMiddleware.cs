using Microsoft.AspNetCore.Http;
using Irukandji.Services;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Irukandji.Middleware;

public class QualityRewriteMiddleware
{
    private readonly RequestDelegate _next;

    public QualityRewriteMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task Invoke(HttpContext context, ILibraryManager libraryManager)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        if (path.Contains("/Items/", StringComparison.OrdinalIgnoreCase) && 
            path.Contains("/Images/", StringComparison.OrdinalIgnoreCase))
        {
            await ProcessImageRequest(context, libraryManager);
        }

        await _next(context);
    }

    private async Task ProcessImageRequest(HttpContext context, ILibraryManager libraryManager)
    {
        var query = context.Request.Query;
        string? format = query["format"].ToString().ToLowerInvariant();
        
        var config = Plugin.Instance?.Configuration;
        if (config == null) return;

        bool isMobile = ClientDetector.IsMobile(context);
        int quality = isMobile ? config.MobileQuality : config.TargetQuality;

        // Logic for PNG conversion (intercepting requests where format is PNG or not specified)
        if (string.IsNullOrEmpty(format) || format == "png")
        {
            var requestPath = context.Request.Path.Value ?? string.Empty;
            var itemId = ExtractItemId(requestPath);
            
            if (itemId != Guid.Empty)
            {
                var item = libraryManager.GetItemById(itemId);
                if (item != null)
                {
                    bool hasAlpha = DetermineAlphaSupport(item, requestPath);
                    
                    string newFormat = hasAlpha ? "webp" : "jpg";
                    
                    // Update the request format
                    var queryDict = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(context.Request.QueryString.ToString());
                    queryDict["format"] = newFormat;
                    context.Request.QueryString = new QueryString(Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString("", queryDict));
                    
                    format = newFormat;
                }
            }
        }

        // Apply quality rewrite for lossy formats
        if (format == "jpg" || format == "jpeg" || format == "webp")
        {
            var queryDict = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(context.Request.QueryString.ToString());
            queryDict["quality"] = quality.ToString(CultureInfo.InvariantCulture);
            
            var newQueryString = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString("", queryDict);
            context.Request.QueryString = new QueryString(newQueryString);
        }
    }

    private Guid ExtractItemId(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int itemIndex = Array.IndexOf(parts, "Items");
        if (itemIndex >= 0 && itemIndex + 1 < parts.Length)
        {
            if (Guid.TryParse(parts[itemIndex + 1], out var id)) return id;
        }
        return Guid.Empty;
    }

    private bool DetermineAlphaSupport(BaseItem item, string path)
    {
        // 1. Fast Heuristic: Logos and Art are almost always transparent
        if (path.Contains("/Logo", StringComparison.OrdinalIgnoreCase) || 
            path.Contains("/Art", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 2. Identify the specific image being requested
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int imagesIndex = Array.IndexOf(parts, "Images");
        ItemImageInfo? info = null;

        if (imagesIndex >= 0 && imagesIndex + 1 < parts.Length)
        {
            var typeString = parts[imagesIndex + 1];
            if (Enum.TryParse<ImageType>(typeString, true, out var type))
            {
                info = item.ImageInfos.FirstOrDefault(i => i.Type == type);
            }
        }

        info ??= item.ImageInfos.FirstOrDefault(i => i.Type == ImageType.Primary);

        // 3. Fast Header Probe: If the source is a PNG, check the IHDR chunk for Alpha channel
        if (info != null && !string.IsNullOrEmpty(info.Path) && 
            info.Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            return CheckPngHeaderForAlpha(info.Path);
        }

        return false;
    }

    /// <summary>
    /// Reads the PNG header to check for an alpha channel.
    /// This is the "fastest method possible without scanning every pixel".
    /// </summary>
    private bool CheckPngHeaderForAlpha(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return false;

            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] buffer = new byte[26];
            if (fs.Read(buffer, 0, 26) < 26) return false;

            // Check PNG Signature: 89 50 4E 47 0D 0A 1A 0A
            if (buffer[0] != 0x89 || buffer[1] != 0x50 || buffer[2] != 0x4E || buffer[3] != 0x47) return false;

            // The IHDR chunk starts at byte 12. 
            // The Color Type is the 26th byte (index 25).
            // Values: 4 (Greyscale + Alpha) or 6 (RGBA) indicate transparency support.
            byte colorType = buffer[25];
            return colorType == 4 || colorType == 6;
        }
        catch
        {
            // If we can't read the file, assume no alpha to favor JPG conversion
            return false;
        }
    }
}
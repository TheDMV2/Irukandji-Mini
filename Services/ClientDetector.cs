using Microsoft.AspNetCore.Http;
using System.Text.RegularExpressions;

namespace Irukandji.Services;

public static class ClientDetector
{
    private static readonly Regex MobileRegex = new Regex(
        @"Android|iPhone|iPad|iPod|BlackBerry|IEMobile|Opera Mini", 
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static bool IsMobile(HttpContext context)
    {
        // 1. Check User-Agent
        var userAgent = context.Request.Headers.UserAgent.ToString();
        if (!string.IsNullOrEmpty(userAgent) && MobileRegex.IsMatch(userAgent))
        {
            return true;
        }

        // 2. Check X-Emby-Authorization header for Client/Device info
        if (context.Request.Headers.TryGetValue("X-Emby-Authorization", out var authHeader))
        {
            var authValue = authHeader.ToString();
            return authValue.Contains("Mobile", StringComparison.OrdinalIgnoreCase) || 
                   authValue.Contains("Android", StringComparison.OrdinalIgnoreCase) || 
                   authValue.Contains("iOS", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
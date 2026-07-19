using MediaBrowser.Model.Plugins;

namespace Irukandji.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    public int TargetQuality { get; set; } = 76;
    public int MobileQuality { get; set; } = 55;
}
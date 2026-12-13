// stopgap, hand over to base (C-14)
using Base.Web.Settings;

namespace Gehalt.Integrations.Paperless;

/// <summary>The settings of the Paperless reader (OPS-03).</summary>
public static class PaperlessSettings
{
    /// <summary>How often a connection is searched for new finds, in minutes; empty means <see cref="DefaultSearchMinutes"/>.</summary>
    public const string SearchMinutes = "paperless.search_minutes";

    public const int DefaultSearchMinutes = 60;

    public static SettingRule SearchMinutesRule => SettingRule.Int(SearchMinutes, SettingScope.Instance, 15, 1440);
}

using Base.Service;
using Base.Ui;
using Base.Web.Pages;

namespace Gehalt.Salary;

/// <summary>The settings: the list of the base's areas on a phone; on a computer the side menu lists them.</summary>
[Page("/settings", Permissions.Session)]
public sealed class SettingsPage : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page)
    {
        page.Title("settings.title").Layout("narrow stack");
        page.Add(new SettingsAreas());
    }
}

using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;

namespace KitC4T.Windows.Pages;

internal sealed class GlamourerPreviewPage
{
    private readonly Plugin plugin;

    public GlamourerPreviewPage(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        UiKit.PageHeader(FontAwesomeIcon.User, Loc.T("Nav.GlamourerPreview"), Loc.T("GlamourerPreview.Description"));

        var enabled = plugin.Configuration.GlamourerPreviewEnabled;
        if (UiKit.Toggle(Loc.T("GlamourerPreview.EnableCheckbox") + "##glamEnable", ref enabled))
        {
            plugin.SetGlamourerPreviewEnabled(enabled);
        }

        ImGui.Spacing();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.ExternalLinkAlt, Loc.T("GlamourerPreview.OpenWindow")))
        {
            plugin.ToggleGlamourerPreviewWindow();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("/ctglamourer");

        UiKit.Section(Loc.T("GlamourerPreview.ViewHeader"));
        var crop = plugin.Configuration.GlamourerCropImages;
        if (UiKit.Toggle(Loc.T("Wardrobe.CropSetting") + "##glamCrop", ref crop))
        {
            plugin.Configuration.GlamourerCropImages = crop;
            plugin.SaveConfiguration();
        }

        var details = plugin.Configuration.GlamourerShowDetails;
        if (UiKit.Toggle(Loc.T("Wardrobe.ToggleDetails") + "##glamDetails", ref details))
        {
            plugin.Configuration.GlamourerShowDetails = details;
            plugin.SaveConfiguration();
        }

        ImGui.SetNextItemWidth(UiKit.FieldWidth(220f));
        var size = plugin.Configuration.GlamourerCardSize;
        if (ImGui.SliderFloat(Loc.T("Wardrobe.CardSize"), ref size, 100f, 260f, "%.0f px"))
        {
            plugin.Configuration.GlamourerCardSize = size;
            plugin.SaveConfiguration();
        }

        ImGui.Spacing();
        UiKit.Hint(Loc.T("Wardrobe.PageHint"));
    }
}

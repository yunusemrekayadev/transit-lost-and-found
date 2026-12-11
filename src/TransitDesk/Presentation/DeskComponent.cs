using Microsoft.AspNetCore.Components;

namespace TransitDesk.Presentation;

public abstract class DeskComponent : ComponentBase
{
    [Inject] protected NavigationManager Navigation { get; set; } = default!;
    [Parameter] public string? Locale { get; set; }
    protected string Language => Copy.FromPath(Navigation.ToAbsoluteUri(Navigation.Uri).AbsolutePath);
    protected string L(string key) => Copy.Text(Language, key);
    protected string Link(string page = "") => $"/{Language}{page}";
    protected string Day(DateOnly date) => Copy.Day(Language, date);
    protected string Ref(string key, int id) => L(key).Replace("%{id}", id.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

    protected string Alternate(string language)
    {
        var uri = new Uri(Navigation.Uri);
        var localizedPath = uri.AbsolutePath.Length >= 3 ? uri.AbsolutePath[3..] : "";
        return $"/{language}{localizedPath}{uri.Query}";
    }
}

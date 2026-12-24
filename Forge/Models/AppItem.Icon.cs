using System.Text.Json.Serialization;
using System.Windows;

namespace Forge.Models;

public partial class AppItem
{
    [JsonIgnore]
    public string IconDisplay
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Icon))
            {
                return PlaceholderIcon;
            }

            try
            {
                var uri = new Uri(
                    $"pack://application:,,,{Icon}",
                    UriKind.Absolute);

                Application.GetResourceStream(uri);

                return Icon;
            }
            catch
            {
                return PlaceholderIcon;
            }
        }
    }
}

using Avalonia;
using Avalonia.Markup.Xaml;

namespace Dayline
{
    public partial class App : Application
    {
        public override void Initialize() { AvaloniaXamlLoader.Load(this); }
    }
}

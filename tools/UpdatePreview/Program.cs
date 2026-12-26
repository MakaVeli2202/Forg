using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forge.Views;

class Preview
{
    [STAThread]
    static void Main(string[] args)
    {
        var app = new Application();
        app.Resources.Add("BooleanToVisibilityConverter", new BooleanToVisibilityConverter());
        foreach (var name in new[] { "Colors", "Styles", "Icons" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary {
                Source = new Uri($"pack://application:,,,/Forge;component/Resources/{name}.xaml") });
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherSynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var folder = Directory.CreateDirectory(args[0]);
        void Save(UserControl page, string name)
        {
            var surface = new Border { Background = new SolidColorBrush(Color.FromRgb(22,22,23)), Child = page };
            var size = new Size(960, 760);
            surface.Measure(size);
            surface.Arrange(new Rect(size));
            surface.UpdateLayout();
            var bitmap = new RenderTargetBitmap(960,760,96,96,PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(folder.FullName,name + ".png"));
            png.Save(output);
            surface.Child = null;
        }
        Save(new GamingView(), "Gaming");
        Save(new IsoView(), "ISO");
        var settings = new SettingsView();
        settings.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var button = (Button)settings.FindName("UpdateButton");
        var status = (TextBlock)settings.FindName("UpdateStatus");
        Save(settings, "Settings");
        async Task Check()
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Save(settings, "Checking");
            ((Button)settings.FindName("CancelUpdate")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!button.IsEnabled) await Task.Delay(50);
            if (!status.Text.Contains("cancelled")) throw new Exception(status.Text);
            Save(settings, "Cancelled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            while (!button.IsEnabled) await Task.Delay(50);
            Console.WriteLine(status.Text);
            Save(settings, "Result");
            if (!status.Text.StartsWith("Up to date")) throw new Exception(status.Text);
        }
        var task = Check();
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }
}

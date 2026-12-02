using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkiaSharp;
using Xunit;

namespace Watermark.Avalonia.Tests;

public sealed class DesktopInputCaretTests
{
    private static readonly SolidColorBrush CaretBrush = new(Colors.Magenta);

    [AvaloniaTheory]
    [InlineData("account-field", "xlz")]
    [InlineData("password", "secret")]
    [InlineData("template-library-search", "搜索模板")]
    [InlineData("text-composer-literal", "Title\n第二行")]
    [InlineData("wrapped", "A long line that wraps into the next row")]
    [InlineData("layer", "AB\tCD")]
    [InlineData("numeric", "123.45")]
    [InlineData("long", "long-password-emaillllllll@example.com")]
    public void DesktopInputs_PaintOneCaretAtTheInsertionBoundary(string kind, string text)
    {
        var field = new TextBox { Width = kind is "long" or "wrapped" ? 100 : 230, CaretBrush = CaretBrush, CaretBlinkInterval = TimeSpan.Zero };
        var numeric = new NumericUpDown { Width = 230 };
        var root = new StackPanel { Margin = new Thickness(20), Children = { kind == "numeric" ? numeric : field, new Button { Content = "Next" } } };
        var window = new Window { Width = 320, Height = 220, Content = root };
        if (kind == "password") field.PasswordChar = '●';
        if (kind == "text-composer-literal") field.AcceptsReturn = true;
        if (kind == "wrapped")
        {
            field.AcceptsReturn = true;
            field.TextWrapping = TextWrapping.Wrap;
        }
        if (kind == "layer") field.Classes.AddRange(new[] { "desktop-layer-name", "windows-layer-name" });
        else field.Classes.Add(kind);

        window.Show();
        try
        {
            if (kind == "numeric")
            {
                field = Assert.Single(numeric.GetVisualDescendants().OfType<TextBox>());
                field.CaretBrush = CaretBrush;
                field.CaretBlinkInterval = TimeSpan.Zero;
            }

            Assert.True(field.Focus());
            window.KeyTextInput(text);
            Assert.Equal(text, field.Text);
            Assert.Equal(text.Length, field.CaretIndex);
            var presenter = Assert.Single(field.GetVisualDescendants().OfType<TextPresenter>());
            Assert.IsType<DesktopInputCaret>(AdornerLayer.GetAdorner(field));
            Assert.Equal(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(presenter.CaretBrush).Color);
            AssertCaretAtInsertion(window, field);

            window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.Equal(text.Length - 1, field.CaretIndex);
            AssertCaretAtInsertion(window, field);

            field.SelectAll();
            Assert.Empty(CaretColumns(window));
            root.Children.OfType<Button>().Single().Focus();
            Assert.Null(AdornerLayer.GetAdorner(field));
            Assert.Empty(CaretColumns(window));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DesktopInputs_UseTheInputMethodCompositionCursor()
    {
        var field = new TextBox { CaretBrush = CaretBrush, CaretBlinkInterval = TimeSpan.Zero };
        var window = new Window { Width = 320, Height = 120, Content = new Border { Padding = new Thickness(20), Child = field } };
        window.Show();
        try
        {
            Assert.True(field.Focus());
            window.KeyTextInput("你好");
            var client = GetInputClient(field);
            client.SetPreeditText("shijie", 2);
            AssertCaretAtInsertion(window, field);
            client.SetPreeditText("shijie", 6);
            AssertCaretAtInsertion(window, field);
        }
        finally { window.Close(); }
    }

    private static void AssertCaretAtInsertion(Window window, TextBox field)
    {
        var columns = CaretColumns(window);
        var client = GetInputClient(field);
        var expected = field.TranslatePoint(client.CursorRectangle.TopLeft, window)!.Value.X;
        var presenter = (TextPresenter)client.TextViewVisual;
        var scroll = field.GetVisualDescendants().OfType<ScrollViewer>().Single();
        Assert.True(columns.Length == 1, $"Caret columns [{string.Join(", ", columns)}], expected {client.CursorRectangle}, field {field.Bounds}, presenter {presenter.Bounds}, " +
            $"adorner {AdornerLayer.GetAdorner(field)?.Bounds}, offset {scroll.Offset}, viewport {scroll.Viewport}, extent {scroll.Extent}");
        Assert.All(columns, column => Assert.InRange(column, Math.Floor(expected), Math.Ceiling(expected) + 1));
    }

    private static TextInputMethodClient GetInputClient(TextBox field)
    {
        var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        field.RaiseEvent(request);
        return Assert.IsAssignableFrom<TextInputMethodClient>(request.Client);
    }

    private static int[] CaretColumns(Window window)
    {
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame()!;
        using var png = new MemoryStream();
        frame.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray());
        return Enumerable.Range(0, bitmap.Width).Where(x => Enumerable.Range(0, bitmap.Height)
            .Any(y => bitmap.GetPixel(x, y) == SKColors.Magenta)).ToArray();
    }
}

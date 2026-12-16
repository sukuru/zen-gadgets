using System;
using System.Windows;
using System.Windows.Media;
using ZenGadgets.Gadgets.Clip;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Pass;

public partial class ZenPassView : UserControl
{
    private static readonly SolidColorBrush BrushGood = Freeze(Color.FromRgb(52, 211, 153));
    private static readonly SolidColorBrush BrushWarn = Freeze(Color.FromRgb(251, 191, 36));
    private static readonly SolidColorBrush BrushWeak = Freeze(Color.FromRgb(248, 113, 113));

    private readonly ZenClipService _clipService;
    private bool _suppress;

    public ZenPassView(ZenClipService clipService)
    {
        _suppress = true;
        InitializeComponent();
        _suppress = false;
        _clipService = clipService;

        Loaded += (_, _) => GeneratePassword();
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void GeneratePassword()
    {
        if (TxtGenerated == null || SldLength == null) return;
        int len = (int)Math.Round(SldLength.Value);
        TxtLength.Text = len.ToString();

        var opts = new PassOptions
        {
            Length = len,
            IncludeUpper = ChkUpper.IsChecked == true,
            IncludeLower = ChkLower.IsChecked == true,
            IncludeDigits = ChkDigits.IsChecked == true,
            IncludeSymbols = ChkSymbols.IsChecked == true,
            ExcludeAmbiguous = ChkNoAmbiguous.IsChecked == true
        };

        string pw = ZenPassEngine.Generate(opts);
        ShowSecret(pw);
    }

    private void ShowSecret(string value)
    {
        TxtGenerated.Text = value;
        var (bits, label) = ZenPassEngine.EstimateStrength(value);
        TxtStrength.Text = $"{label} ({bits:0} bits)";
        TxtStrength.Foreground = bits >= 72 ? BrushGood : (bits >= 48 ? BrushWarn : BrushWeak);
    }

    private void BtnRegen_Click(object sender, RoutedEventArgs e)
    {
        GeneratePassword();
        TxtStatus.Text = "新しいパスワードを生成しました。";
    }

    private void BtnPassphrase_Click(object sender, RoutedEventArgs e)
    {
        ShowSecret(ZenPassEngine.GeneratePassphrase(4));
        TxtStatus.Text = "覚えやすいパスフレーズを生成しました。";
    }

    private void BtnUuid_Click(object sender, RoutedEventArgs e)
    {
        ShowSecret(ZenPassEngine.GenerateUuidV4());
        TxtStatus.Text = "UUID v4 を生成しました。";
    }

    private void BtnCopySecret_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(TxtGenerated.Text)) return;
        bool ok = _clipService.CopySecretWithoutHistory(TxtGenerated.Text);
        TxtStatus.Text = ok
            ? "クリップボードにコピーしました（Zen Clip 履歴には保存されません）。"
            : "クリップボードへのコピーに失敗しました。";
    }

    private void Option_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_suppress) GeneratePassword();
    }

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        if (!_suppress) GeneratePassword();
    }
}

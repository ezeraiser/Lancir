using System.Windows;
using System.Windows.Automation;
using Lancir.App.Services;
using Wpf.Ui.Controls;

namespace Lancir.App.Views;

public enum DialogKind
{
    Info,
    Question,
    Warning,

    /// <summary>Geri alınamayan işlem: onay düğmesi kırmızıdır, Enter vazgeçer.</summary>
    Danger,
}

/// <summary>Windows'un ileti kutusu yerine kullanılan, Lancir temalı bilgi ve onay kutusu.</summary>
public partial class MessageDialogWindow : OverlayDialog
{
    private MessageDialogWindow(string title, string message, DialogKind kind, string accept, string? cancel)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        AutomationProperties.SetHelpText(this, message); // ekran okuyucu kutu açılınca iletiyi de okusun

        (KindIcon.Symbol, var brush) = kind switch
        {
            DialogKind.Question => (SymbolRegular.QuestionCircle24, "SystemFillColorAttentionBrush"),
            DialogKind.Warning => (SymbolRegular.Warning24, "SystemFillColorCautionBrush"),
            DialogKind.Danger => (SymbolRegular.Warning24, "SystemFillColorCriticalBrush"),
            _ => (SymbolRegular.Info24, "SystemFillColorAttentionBrush"),
        };
        KindIcon.SetResourceReference(ForegroundProperty, brush);

        AcceptButton.Content = accept;
        AcceptButton.Appearance = kind == DialogKind.Danger ? ControlAppearance.Danger : ControlAppearance.Primary;
        CancelButton.Content = cancel;
        CancelButton.Visibility = cancel is null ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) => (kind == DialogKind.Danger && cancel is not null ? CancelButton : AcceptButton).Focus();
    }

    private void OnAcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>Tek düğmeli bilgi ya da uyarı.</summary>
    public static void Tell(string title, string message, DialogKind kind = DialogKind.Info) =>
        new MessageDialogWindow(title, message, kind, Loc.T("Tamam"), null).ShowOverLancir();

    /// <summary>Onay ister; yalnızca <paramref name="accept"/> düğmesine basılırsa true.</summary>
    public static bool Confirm(string title, string message, string accept, DialogKind kind = DialogKind.Question, string? cancel = null) =>
        new MessageDialogWindow(title, message, kind, accept, cancel ?? Loc.T("Vazgeç")).ShowOverLancir();
}

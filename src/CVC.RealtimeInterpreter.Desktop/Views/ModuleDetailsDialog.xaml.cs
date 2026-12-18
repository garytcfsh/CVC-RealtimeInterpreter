using System.Windows;
using CVC.RealtimeInterpreter.Desktop.ViewModels;

namespace CVC.RealtimeInterpreter.Desktop.Views;

public partial class ModuleDetailsDialog : Window
{
    private readonly ServiceModelViewModel? model;

    public ModuleDetailsDialog(ServiceStatusCard card, ServiceModelViewModel? model, bool chinese)
    {
        this.model = model;
        InitializeComponent();
        DataContext = card;
        Title = card.Title;
        ModelText.Text = model is null
            ? (chinese ? "尚未選擇 model，請至設定 → AI 選擇。" : "No model selected. Choose one in Settings → AI.")
            : $"{model.Name} · {model.ConnectionLabelText}\n{model.ModelId}";
        PromptEditor.Text = model?.Prompt ?? string.Empty;
        PromptEditor.IsEnabled = model?.SupportsPrompt == true;
        PromptHeading.Text = model?.SupportsPrompt == true ? model.PromptLabel : "Prompt";
        PromptNotice.Text = model?.SupportsPrompt == true ? model.PromptPlaceholder
            : (chinese ? "此 model 不支援 prompt，或尚未選擇 model。" : "This model does not support a prompt, or no model is selected.");
        ApplyNotice.Text = chinese
            ? "儲存會同步更新 AI 設定。STT 與翻譯於下次啟動工作階段套用；TTS 於下次生成語音套用。"
            : "Saving updates AI settings. STT and translation apply on the next session; TTS applies on the next speech generation.";
        SaveButton.Content = chinese ? "儲存" : "Save";
        SaveButton.IsEnabled = model?.SupportsPrompt == true;
        CloseButton.Content = chinese ? "關閉" : "Close";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (model?.SupportsPrompt == true)
        {
            model.Prompt = PromptEditor.Text;
            DialogResult = true;
        }
    }
}

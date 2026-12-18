using System.Resources;

namespace AuraTxt.Resources;

/// Hand-written (not resx-designer-generated) so the class and its members are
/// public — WPF's XAML compiler can't resolve {x:Static} against the `internal`
/// class the MSBuild:Compile resx generator produces, even within the same
/// assembly. The .resx files are still the storage/translation format and still
/// drive satellite-assembly culture fallback via ResourceManager as normal;
/// only the C# accessor is hand-written. See SPEC.md §5.9.
public static class Strings
{
    private static readonly ResourceManager Rm =
        new("AuraTxt.Resources.Strings", typeof(Strings).Assembly);

    public static string Tray_ServicePause         => Rm.GetString(nameof(Tray_ServicePause))!;
    public static string Tray_ServiceResume        => Rm.GetString(nameof(Tray_ServiceResume))!;
    public static string Tray_HideMenu             => Rm.GetString(nameof(Tray_HideMenu))!;
    public static string Tray_ShowMenu             => Rm.GetString(nameof(Tray_ShowMenu))!;
    public static string Tray_ReloadSettings       => Rm.GetString(nameof(Tray_ReloadSettings))!;
    public static string Tray_Settings             => Rm.GetString(nameof(Tray_Settings))!;
    public static string Tray_About                => Rm.GetString(nameof(Tray_About))!;
    public static string Tray_Exit                 => Rm.GetString(nameof(Tray_Exit))!;
    public static string Tray_SaveClipboardHistory => Rm.GetString(nameof(Tray_SaveClipboardHistory))!;
    public static string Tray_ClipboardHistorySavedFormat => Rm.GetString(nameof(Tray_ClipboardHistorySavedFormat))!;
    public static string Tray_ClipboardHistorySaveFailed  => Rm.GetString(nameof(Tray_ClipboardHistorySaveFailed))!;
    public static string About_WindowTitle         => Rm.GetString(nameof(About_WindowTitle))!;
    public static string About_RuntimeFormat       => Rm.GetString(nameof(About_RuntimeFormat))!;
    public static string About_CheckingForUpdates  => Rm.GetString(nameof(About_CheckingForUpdates))!;
    public static string About_UpToDate            => Rm.GetString(nameof(About_UpToDate))!;
    public static string About_UpdateAvailableFormat => Rm.GetString(nameof(About_UpdateAvailableFormat))!;
    public static string About_CheckFailed         => Rm.GetString(nameof(About_CheckFailed))!;
    public static string About_AutoUpdateLabel     => Rm.GetString(nameof(About_AutoUpdateLabel))!;
    public static string About_GitHubTooltip       => Rm.GetString(nameof(About_GitHubTooltip))!;
    public static string About_HomepageLabel       => Rm.GetString(nameof(About_HomepageLabel))!;
    public static string About_ReleasesLabel       => Rm.GetString(nameof(About_ReleasesLabel))!;
    public static string Common_Close              => Rm.GetString(nameof(Common_Close))!;
    public static string Common_Cancel             => Rm.GetString(nameof(Common_Cancel))!;
    public static string Common_EditPromptTooltip  => Rm.GetString(nameof(Common_EditPromptTooltip))!;
    public static string Common_RegenerateTooltip  => Rm.GetString(nameof(Common_RegenerateTooltip))!;
    public static string Common_ReplaceTooltip     => Rm.GetString(nameof(Common_ReplaceTooltip))!;
    public static string Common_CopyTooltip        => Rm.GetString(nameof(Common_CopyTooltip))!;
    public static string Common_PinTooltip         => Rm.GetString(nameof(Common_PinTooltip))!;
    public static string ClipHistory_Title         => Rm.GetString(nameof(ClipHistory_Title))!;
    public static string ClipHistory_SearchHint    => Rm.GetString(nameof(ClipHistory_SearchHint))!;
    public static string ClipHistory_Empty         => Rm.GetString(nameof(ClipHistory_Empty))!;
    public static string ClipHistory_HistoryTab    => Rm.GetString(nameof(ClipHistory_HistoryTab))!;
    public static string Common_OK                 => Rm.GetString(nameof(Common_OK))!;
    public static string Snippet_AddTab            => Rm.GetString(nameof(Snippet_AddTab))!;
    public static string Snippet_AddAbove          => Rm.GetString(nameof(Snippet_AddAbove))!;
    public static string Snippet_AddBelow          => Rm.GetString(nameof(Snippet_AddBelow))!;
    public static string Snippet_MoveUp            => Rm.GetString(nameof(Snippet_MoveUp))!;
    public static string Snippet_MoveDown          => Rm.GetString(nameof(Snippet_MoveDown))!;
    public static string Snippet_Edit              => Rm.GetString(nameof(Snippet_Edit))!;
    public static string Snippet_Rename            => Rm.GetString(nameof(Snippet_Rename))!;
    public static string Snippet_Delete            => Rm.GetString(nameof(Snippet_Delete))!;
    public static string Snippet_NameLabel         => Rm.GetString(nameof(Snippet_NameLabel))!;
    public static string Snippet_NameInvalid       => Rm.GetString(nameof(Snippet_NameInvalid))!;
    public static string Snippet_NameExists        => Rm.GetString(nameof(Snippet_NameExists))!;
    public static string Snippet_DeleteConfirmFormat => Rm.GetString(nameof(Snippet_DeleteConfirmFormat))!;
    public static string Snippet_ErrorFormat       => Rm.GetString(nameof(Snippet_ErrorFormat))!;
    public static string Paste_FailedCopied        => Rm.GetString(nameof(Paste_FailedCopied))!;
    public static string Common_NoResult           => Rm.GetString(nameof(Common_NoResult))!;
    public static string Snippet_Conflict          => Rm.GetString(nameof(Snippet_Conflict))!;
    public static string Snippet_ConflictDraftCopied => Rm.GetString(nameof(Snippet_ConflictDraftCopied))!;
    public static string Snippet_FileHeader        => Rm.GetString(nameof(Snippet_FileHeader))!;
    public static string Snippet_EditHint          => Rm.GetString(nameof(Snippet_EditHint))!;
    public static string Snippet_EmptyHint         => Rm.GetString(nameof(Snippet_EmptyHint))!;
    public static string PromptEdit_SaveButton     => Rm.GetString(nameof(PromptEdit_SaveButton))!;
    public static string PromptEdit_SaveConfirmFormat => Rm.GetString(nameof(PromptEdit_SaveConfirmFormat))!;
    public static string PromptEdit_SaveFailedFormat  => Rm.GetString(nameof(PromptEdit_SaveFailedFormat))!;
    public static string PromptEdit_Saved             => Rm.GetString(nameof(PromptEdit_Saved))!;
    public static string PromptEdit_InlineNoFile   => Rm.GetString(nameof(PromptEdit_InlineNoFile))!;
    public static string Interactive_InputLabel    => Rm.GetString(nameof(Interactive_InputLabel))!;
    public static string Interactive_ResultLabel   => Rm.GetString(nameof(Interactive_ResultLabel))!;
    public static string PromptEdit_Title          => Rm.GetString(nameof(PromptEdit_Title))!;
    public static string PromptEdit_BuiltinTitle   => Rm.GetString(nameof(PromptEdit_BuiltinTitle))!;
    public static string PromptEdit_GenerateButton => Rm.GetString(nameof(PromptEdit_GenerateButton))!;
}

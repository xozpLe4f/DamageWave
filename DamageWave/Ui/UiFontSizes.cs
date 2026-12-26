namespace DamageWave.Ui;

/// <summary>
/// 設定画面の書体の大きさ。ImGui には、文字の大きさではなく1行の高さで伝える。
/// Noto Sans CJK の1行の高さは、文字の大きさの 1.448 倍。
/// </summary>
internal static class UiFontSizes
{
    private const float NotoLine = 1.448f;

    public static float LineHeightOf(UiFont font) => font switch
    {
        UiFont.Small => 14f * NotoLine,
        UiFont.Body => 16f * NotoLine,
        UiFont.Heading => 18f * NotoLine,
        _ => 20f,
    };
}

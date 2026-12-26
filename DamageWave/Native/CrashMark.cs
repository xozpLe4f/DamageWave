using System.IO;

namespace DamageWave.Native;

/// <summary>
/// 「ゲームのUIとして描いている最中」であることを、小さなファイルで残す。
/// 正常に終われば消えるので、次に始めたときに残っていれば、使っている間にゲームが落ちたと分かる。
/// </summary>
internal sealed class CrashMark(string path)
{
    /// <summary>前回の印が残っているか。</summary>
    public bool Exists => File.Exists(path);

    public void Set()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "DamageWave is drawing through the game UI.");
    }

    public void Clear() => File.Delete(path);
}

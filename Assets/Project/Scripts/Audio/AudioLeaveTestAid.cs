using System.Collections;
using System.IO;
using System.Text;
using Railbound.BR;
using Railbound.UI;
using UnityEngine;

namespace Railbound.Audio
{
    /// <summary>
    /// Test aid, full client: <c>-audioleave DIR</c> (with <c>-autoplay</c>). In the match it records the graphics state (quality
    /// level, LOD bias, anisotropic filtering, upscaler, anti-aliasing) and screenshots; then starts a long sound (the zone siren),
    /// leaves the match the way RETURN TO LOBBY does, and in the lobby lists every sound still playing. DIR/audioleave.txt, DIR/*.png.
    /// </summary>
    public class AudioLeaveTestAid : MonoBehaviour
    {
        private string dir;
        private readonly StringBuilder r = new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != "-audioleave" || Application.isBatchMode) continue;
                var go = new GameObject("[Test] Audio Leave");
                DontDestroyOnLoad(go);
                go.AddComponent<AudioLeaveTestAid>().dir = a[i + 1];
                return;
            }
        }

        private void Graphics(string where)
        {
            r.AppendLine($"[{where}] quality {QualitySettings.names[QualitySettings.GetQualityLevel()]}, lodBias {QualitySettings.lodBias:0.0}, aniso {QualitySettings.anisotropicFiltering}, mip limit {QualitySettings.globalTextureMipmapLimit}, " +
                         $"DLSS {PlayerPrefs.GetInt("Graphics_DLSS", 0)} mode {PlayerPrefs.GetInt("Graphics_DLSSQuality", -1)}, FSR {PlayerPrefs.GetInt("Graphics_FSR", 0)}, AA {PlayerPrefs.GetInt("Graphics_AntiAliasing", -1)}; menu copies: DLSS {PlayerPrefs.GetString("Switch_DLSS", "-")} mode {PlayerPrefs.GetInt("HorizontalSelector_DLSSQuality", PlayerPrefs.GetInt("Dropdown_DLSSQuality", -1))} FSR {PlayerPrefs.GetString("Switch_FSR", "-")} AA {PlayerPrefs.GetInt("HorizontalSelector_AntiAliasing", PlayerPrefs.GetInt("Dropdown_AntiAliasing", -1))}; screen {Screen.width}x{Screen.height}");
        }

        private static string Playing()
        {
            var sb = new StringBuilder(); int n = 0;
            foreach (var s in FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (s == null || !s.isPlaying || s.volume <= 0.001f) continue;
                n++;
                sb.Append($"\n    {s.transform.root.name}/{s.name} clip={(s.clip != null ? s.clip.name : "-")} vol={s.volume:0.00} loop={s.loop} scene={s.gameObject.scene.name}");
            }
            return n + sb.ToString();
        }

        private IEnumerator Start()
        {
            Directory.CreateDirectory(dir);
            float t = 0f;
            while (t < 240f && (BRMatchCoordinator.Instance == null || !BRMatchCoordinator.Instance.IsMatchLive)) { t += 0.5f; yield return new WaitForSecondsRealtime(0.5f); }
            if (BRMatchCoordinator.Instance == null) { r.AppendLine("never got into a match"); Done(); yield break; }
            yield return new WaitForSecondsRealtime(12f);
            Graphics("match");
            r.AppendLine("graphics boot: " + Railbound.Rendering.RenderQualityBoot.Report);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "1_match.png"));
            yield return new WaitForSecondsRealtime(1f);

            bool siren = GameSfx.Play2D("zone_siren", 0.6f);
            yield return new WaitForSecondsRealtime(0.5f);
            r.AppendLine($"before leaving (siren started {siren}), playing: {Playing()}");
            BRMatchCoordinator.Instance.LeaveMatch();

            t = 0f;
            while (t < 60f && RailboundYellowHUDController.Instance == null) { t += 0.25f; yield return new WaitForSecondsRealtime(0.25f); }
            yield return new WaitForSecondsRealtime(2f);
            r.AppendLine($"lobby after {t:0.0} s; sounds faded at the scene change: {AudioLifecycle.LastStopped}");
            r.AppendLine("playing in the lobby: " + Playing());
            Graphics("lobby");
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "2_lobby.png"));
            yield return new WaitForSecondsRealtime(1f);
            Done();
        }

        private void Done()
        {
            File.WriteAllText(Path.Combine(dir, "audioleave.txt"), r.ToString());
            Debug.Log("[AudioLeave] DONE\n" + r);
        }
    }
}

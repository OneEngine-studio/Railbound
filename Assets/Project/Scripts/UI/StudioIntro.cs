using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Video;

namespace Railbound.UI
{
    /// <summary>
    /// The OneEngine Studio logo intro: the studio's own logo film (StreamingAssets/Intro/onEngine.mp4, 8 s, with its sound),
    /// full screen on black, right after Unity's splash screen and before the first menu. Any key or click skips it after half a second;
    /// it fades out into the menu. The menu's own audio waits until it is done. Plays once per launch; never on a server or in a test run
    /// (<c>-introtest DIR</c> forces it and saves a few frames). If the film is missing or cannot play, the menu shows at once.
    /// </summary>
    public class StudioIntro : MonoBehaviour
    {
        public static bool Finished { get; private set; }
        private static bool started;

        // test runs and servers start straight away
        private static readonly string[] SkipArgs =
        {
            "-nointro", "-server", "-dedicated", "-client", "-host", "-maptest", "-aimtest", "-bottest", "-spectest", "-invtest", "-hittest",
            "-netshot", "-leaveflow", "-partyflow", "-socialshot", "-autoplay", "-rltrain",
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { started = false; Finished = false; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (started || Application.isBatchMode) { Finished = true; return; }
            string[] a = System.Environment.GetCommandLineArgs();
            string testDir = null;
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == "-introtest") testDir = a[i + 1];
            if (testDir == null)
                foreach (var s in a)
                    foreach (var skip in SkipArgs)
                        if (string.Equals(s, skip, System.StringComparison.OrdinalIgnoreCase)) { Finished = true; return; }
            started = true;
            var go = new GameObject("[Intro] OneEngine Studio");
            DontDestroyOnLoad(go);
            go.AddComponent<StudioIntro>().testDir = testDir;
        }

        private const string FilmPath = "Intro/onEngine.mp4";
        private const float PrepareTimeout = 4f, FadeTime = 0.45f, SkipAfter = 0.5f;

        private string testDir;
        private VideoPlayer player;
        private AudioSource audioSource;
        private RenderTexture target;
        private CanvasGroup overlay;
        private RawImage screen;
        private AspectRatioFitter fitter;
        private bool pausedAudio, playing;
        private float waited, t, fadeAt = -1f, nextFrame;
        private int frameNo;

        private void Awake()
        {
            // the first menu's music and sounds wait until the logo is done (the film's own sound ignores the pause)
            AudioListener.pause = true;
            pausedAudio = true;
            BuildScreen();

            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.ignoreListenerPause = true;
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;

            player = gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.isLooping = false;
            player.source = VideoSource.Url;
            player.url = System.IO.Path.Combine(Application.streamingAssetsPath, FilmPath);
            player.renderMode = VideoRenderMode.RenderTexture;
            player.audioOutputMode = VideoAudioOutputMode.AudioSource;
            player.controlledAudioTrackCount = 1;
            player.EnableAudioTrack(0, true);
            player.SetTargetAudioSource(0, audioSource);
            player.skipOnDrop = true;
            player.errorReceived += (_, message) => { Debug.LogWarning("[Intro] The logo film cannot play: " + message); Fade(); };
            player.loopPointReached += _ => Fade();
            player.Prepare();
        }

        private void OnDestroy()
        {
            if (pausedAudio) AudioListener.pause = false;
            if (target != null) { target.Release(); Destroy(target); }
            Finished = true;
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (!playing && fadeAt < 0f)
            {
                // Unity's own splash first, then the film as soon as its first frame is ready
                if (!UnityEngine.Rendering.SplashScreen.isFinished) return;
                waited += dt;
                if (player.isPrepared) StartFilm();
                else if (waited > PrepareTimeout) { Debug.LogWarning("[Intro] The logo film was not ready in time: skipped."); Fade(); }
                return;
            }

            t += dt;
            if (playing && fadeAt < 0f && t > SkipAfter && AnyInput()) Fade();
            if (fadeAt >= 0f)
            {
                float k = Mathf.Clamp01((Time.unscaledTime - fadeAt) / FadeTime);
                overlay.alpha = 1f - k;
                audioSource.volume = 1f - k;
                if (k >= 1f)
                {
                    if (testDir != null) Debug.Log($"[IntroTest] DONE after {t:0.00} s (film {(player != null ? player.time : 0):0.00} s of {(player != null ? player.length : 0):0.00} s)");
                    Destroy(gameObject);
                }
            }

            if (testDir != null && playing && t >= nextFrame && frameNo < 12)
            {
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(testDir, $"intro_{frameNo:00}.png"));
                frameNo++;
                nextFrame = t + 0.7f;
            }
        }

        private void StartFilm()
        {
            int w = (int)player.width, h = (int)player.height;
            if (w <= 0 || h <= 0) { w = 1920; h = 1080; }
            target = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { name = "Intro film" };
            target.Create();
            player.targetTexture = target;
            screen.texture = target;
            screen.color = Color.white;
            fitter.aspectRatio = (float)w / h;
            player.Play();
            playing = true;
            if (testDir != null) { System.IO.Directory.CreateDirectory(testDir); Debug.Log($"[IntroTest] started: {w}x{h}, {player.length:0.00} s, audio tracks {player.audioTrackCount}"); }
        }

        private void Fade()
        {
            if (fadeAt >= 0f) return;
            fadeAt = Time.unscaledTime;
        }

        private static bool AnyInput()
        {
            if (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame) return true;
            if (Mouse.current != null && (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame)) return true;
            var pad = Gamepad.current;
            return pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame);
        }

        // black, full screen, above everything; the film keeps its own shape (black bars on other screen shapes)
        private void BuildScreen()
        {
            var cgo = new GameObject("Intro Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            cgo.transform.SetParent(transform, false);
            var canvas = cgo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            overlay = cgo.GetComponent<CanvasGroup>();
            overlay.blocksRaycasts = true;

            var back = new GameObject("Black", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            back.SetParent(cgo.transform, false);
            back.anchorMin = Vector2.zero; back.anchorMax = Vector2.one; back.offsetMin = back.offsetMax = Vector2.zero;
            back.GetComponent<Image>().color = Color.black;

            var film = new GameObject("Film", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter)).GetComponent<RectTransform>();
            film.SetParent(cgo.transform, false);
            film.anchorMin = Vector2.zero; film.anchorMax = Vector2.one; film.offsetMin = film.offsetMax = Vector2.zero;
            screen = film.GetComponent<RawImage>();
            screen.color = Color.clear;   // until the first frame
            fitter = film.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 16f / 9f;
        }
    }
}

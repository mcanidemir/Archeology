using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Archeology.Shop
{
    /// <summary>
    /// Full-juice Gold reward feedback:
    /// 1) Floating '+10 GOLD' popup projected at the exact brushed world position (scales in, floats up, fades out).
    /// 2) Rising-pitch procedural metallic coin chime combo as consecutive dirt clumps are cleaned.
    /// </summary>
    public class GoldFeedbackEffect : MonoBehaviour
    {
        private class FloatingPopup
        {
            public RectTransform Rect;
            public Text Label;
            public Vector3 WorldAnchor;
            public float Elapsed;
            public float Duration;
            public float RisePixels;
            public Color BaseColor;
        }

        private const float PopupDuration = 0.85f;
        private const float BonusPopupDuration = 1.15f;

        private readonly List<FloatingPopup> activePopups = new List<FloatingPopup>(8);
        private Transform canvasRoot;
        private Font uiFont;
        private AudioSource audioSource;
        private AudioClip coinChimeClip;
        private EconomyManager boundEconomy;

        public static GoldFeedbackEffect AttachTo(EconomyManager economy)
        {
            if (economy == null)
                return null;

            GoldFeedbackEffect existing = economy.GetComponent<GoldFeedbackEffect>();
            if (existing != null)
                return existing;

            return economy.gameObject.AddComponent<GoldFeedbackEffect>();
        }

        private void Awake()
        {
            uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (uiFont == null)
                uiFont = Font.CreateDynamicFontFromOSFont("Georgia", 20);

            BuildOverlayCanvas();
            BuildProceduralCoinAudio();
        }

        private void OnEnable()
        {
            boundEconomy = GetComponent<EconomyManager>() ?? EconomyManager.Instance;
            if (boundEconomy != null)
                boundEconomy.GoldFeedbackTriggered += HandleGoldFeedback;
        }

        private void OnDisable()
        {
            if (boundEconomy != null)
                boundEconomy.GoldFeedbackTriggered -= HandleGoldFeedback;
        }

        private void OnDestroy()
        {
            if (coinChimeClip != null)
                Destroy(coinChimeClip);
        }

        private void Update()
        {
            if (activePopups.Count == 0)
                return;

            Camera cam = Camera.main;
            if (cam == null)
            {
                PlayerCam pc = FindFirstObjectByType<PlayerCam>();
                if (pc != null) cam = pc.GetComponent<Camera>();
            }
            if (cam == null) cam = FindFirstObjectByType<Camera>();
            float dt = Time.unscaledDeltaTime;

            for (int i = activePopups.Count - 1; i >= 0; i--)
            {
                FloatingPopup p = activePopups[i];
                p.Elapsed += dt;
                float u = Mathf.Clamp01(p.Elapsed / p.Duration);

                if (u >= 1f)
                {
                    if (p.Rect != null) Destroy(p.Rect.gameObject);
                    activePopups.RemoveAt(i);
                    continue;
                }

                // Project world point to screen space and float upward smoothly
                Vector2 screenPos = new Vector2(Screen.width * 0.5f, Screen.height * 0.55f);
                if (cam != null)
                {
                    Vector3 projected = cam.WorldToScreenPoint(p.WorldAnchor);
                    if (projected.z > 0f)
                        screenPos = new Vector2(projected.x, projected.y);
                }

                float easeOut = 1f - (1f - u) * (1f - u);
                p.Rect.position = screenPos + new Vector2(0f, easeOut * p.RisePixels);

                // Elastic pop-in during first 18% of lifetime
                float scale = u < 0.18f
                    ? Mathf.Lerp(0.6f, 1.18f, u / 0.18f)
                    : Mathf.Lerp(1.18f, 1.0f, Mathf.Clamp01((u - 0.18f) / 0.25f));
                p.Rect.localScale = Vector3.one * scale;

                // Fade out smoothly during the last 35%
                float alpha = u > 0.65f ? Mathf.Clamp01(1f - (u - 0.65f) / 0.35f) : 1f;
                Color c = p.BaseColor;
                c.a = alpha;
                p.Label.color = c;
            }
        }

        private void HandleGoldFeedback(int amount, Vector3 worldPos, int comboStep, bool isCompletionBonus)
        {
            SpawnPopup(amount, worldPos, isCompletionBonus);
            PlayRisingCoinChime(comboStep, isCompletionBonus);
        }

        private void SpawnPopup(int amount, Vector3 worldPos, bool isCompletionBonus)
        {
            if (canvasRoot == null)
                return;

            GameObject go = new GameObject("GoldPopup", typeof(RectTransform));
            go.transform.SetParent(canvasRoot, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(260f, 52f);

            Text txt = go.AddComponent<Text>();
            txt.font = uiFont;
            txt.text = isCompletionBonus ? $"+{amount} GOLD  CLEAN BONUS!" : $"+{amount} GOLD";
            txt.fontSize = isCompletionBonus ? 28 : 24;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.raycastTarget = false;

            Color baseCol = isCompletionBonus
                ? new Color(1.0f, 0.92f, 0.42f, 1f)
                : new Color(0.98f, 0.80f, 0.28f, 1f);
            txt.color = baseCol;

            Outline outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0.10f, 0.05f, 0.02f, 0.95f);
            outline.effectDistance = new Vector2(2f, -2f);

            // Slight random horizontal jitter so rapid pops don't stack identically
            Vector3 jittered = worldPos + new Vector3(Random.Range(-0.04f, 0.04f), 0.03f, Random.Range(-0.04f, 0.04f));

            activePopups.Add(new FloatingPopup
            {
                Rect = rt,
                Label = txt,
                WorldAnchor = jittered,
                Elapsed = 0f,
                Duration = isCompletionBonus ? BonusPopupDuration : PopupDuration,
                RisePixels = isCompletionBonus ? 95f : 65f,
                BaseColor = baseCol
            });
        }

        private void PlayRisingCoinChime(int comboStep, bool isCompletionBonus)
        {
            if (audioSource == null || coinChimeClip == null)
                return;

            float pitch = isCompletionBonus
                ? 1.55f
                : Mathf.Clamp(1.0f + Mathf.Max(0, comboStep - 1) * 0.08f, 1.0f, 1.52f);

            audioSource.pitch = pitch;
            audioSource.PlayOneShot(coinChimeClip, isCompletionBonus ? 0.65f : 0.45f);
        }

        private void BuildOverlayCanvas()
        {
            GameObject canvasObj = new GameObject("GoldFeedbackCanvas");
            canvasObj.transform.SetParent(transform, false);
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 120;
            canvasRoot = canvasObj.transform;
        }

        private void BuildProceduralCoinAudio()
        {
            audioSource = GetComponent<AudioSource>();
            if (audioSource == null)
                audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;

            // Synthesize a crisp, bright two-tone metallic coin clink (~0.22s)
            const int sampleRate = 44100;
            const float duration = 0.22f;
            int samples = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[samples];

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float env = Mathf.Exp(-t * 22f);
                float attack = Mathf.Clamp01(t / 0.004f);
                float tone1 = Mathf.Sin(2f * Mathf.PI * 1318.5f * t); // E6
                float tone2 = Mathf.Sin(2f * Mathf.PI * 1975.5f * t) * 0.55f; // B6
                float shimmer = Mathf.Sin(2f * Mathf.PI * 3951.0f * t) * 0.22f * Mathf.Exp(-t * 38f);
                data[i] = (tone1 + tone2 + shimmer) * env * attack * 0.42f;
            }

            coinChimeClip = AudioClip.Create("ProceduralCoinChime", samples, 1, sampleRate, false);
            coinChimeClip.SetData(data, 0);
        }
    }
}

using System;
using UnityEngine;

namespace Archeology.Mining
{
    /// <summary>
    /// Throwable TNT Bundle projectile. Sizzles with a blinking warning glow for <see cref="fuseSeconds"/>,
    /// then blasts a large spherical crater into nearby <see cref="DiggableDirtPatch"/>es while leaving
    /// buried artifacts intact and waking their physics.
    /// </summary>
    public class TntProjectile : MonoBehaviour
    {
        [Header("Explosion Settings")]
        [SerializeField, Min(0.3f)] private float fuseSeconds = 2.2f;
        [SerializeField, Min(1.0f)] private float blastRadius = 3.6f;
        [SerializeField, Min(0f)] private float cameraShakeIntensity = 0.24f;
        [SerializeField, Min(0.05f)] private float cameraShakeDuration = 0.42f;
        [SerializeField, Range(0f, 1f)] private float boomVolume = 0.85f;

        /// <summary>Fired on local detonation so NetworkPlayerAvatar can replicate the crater to co-op friends.</summary>
        public static event Action<Vector3, float> OnAnyLocalTntDetonated;

        private float fuseTimer;
        private bool detonated;
        private MeshRenderer[] renderers;
        private Material flashMat;
        private ParticleSystem fuseSparks;
        private AudioSource audioSource;
        private AudioClip fuseClip;
        private AudioClip boomClip;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private void Start()
        {
            fuseTimer = fuseSeconds;
            renderers = GetComponentsInChildren<MeshRenderer>(true);
            BuildFuseSparks();
            BuildAudio();
        }

        private void OnDestroy()
        {
            if (flashMat != null) Destroy(flashMat);
            if (fuseClip != null) Destroy(fuseClip);
            if (boomClip != null) Destroy(boomClip);
        }

        private void Update()
        {
            if (detonated)
                return;

            fuseTimer -= Time.deltaTime;

            // Accelerating warning blink on the TNT sticks as detonation approaches
            float progress = 1f - Mathf.Clamp01(fuseTimer / Mathf.Max(0.1f, fuseSeconds));
            float blinkRate = Mathf.Lerp(5f, 22f, progress * progress);
            float pulse = (Mathf.Sin(Time.time * blinkRate * Mathf.PI) + 1f) * 0.5f;

            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                Material m = renderers[i].material;
                if (m != null && m.HasProperty(EmissionColorId))
                {
                    m.EnableKeyword("_EMISSION");
                    m.SetColor(EmissionColorId, new Color(1f, 0.35f, 0.05f) * (pulse * Mathf.Lerp(0.4f, 2.2f, progress)));
                }
            }

            if (fuseTimer <= 0f)
            {
                Detonate();
            }
        }

        private void Detonate()
        {
            detonated = true;
            Vector3 blastPos = transform.position;

            // 1. Carve a large crater into any overlapping DiggableDirtPatch
            DiggableDirtPatch[] patches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            for (int i = 0; i < patches.Length; i++)
            {
                patches[i].CarveExplosion(blastPos, blastRadius, playChips: true);
            }

            OnAnyLocalTntDetonated?.Invoke(blastPos, blastRadius);

            // 2. Spawn explosion fireball + debris burst & boom audio on a temporary detached FX object
            SpawnExplosionFX(blastPos);

            // 3. Camera shake scaled by distance to local camera
            CameraShake shake = FindFirstObjectByType<CameraShake>();
            if (shake != null)
            {
                float dist = Vector3.Distance(shake.transform.position, blastPos);
                float falloff = Mathf.Clamp01(1f - dist / 24f);
                if (falloff > 0.05f)
                    shake.Shake(cameraShakeIntensity * falloff, cameraShakeDuration);
            }

            Destroy(gameObject);
        }

        private void SpawnExplosionFX(Vector3 pos)
        {
            GameObject fxObj = new GameObject("TNT_ExplosionFX");
            fxObj.transform.position = pos;

            // Explosion boom sound
            AudioSource src = fxObj.AddComponent<AudioSource>();
            src.spatialBlend = 0.65f;
            src.minDistance = 4f;
            src.maxDistance = 40f;
            AudioClip clip = CreateBoomClip();
            src.PlayOneShot(clip, boomVolume);

            // Fireball & smoke particles
            ParticleSystem ps = fxObj.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.duration = 0.4f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4.5f, 11.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.72f);
            main.gravityModifier = 0.45f;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.62f, 0.12f, 1f),
                new Color(0.90f, 0.20f, 0.06f, 1f));

            ParticleSystem.EmissionModule em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 55) });

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.45f;

            ParticleSystemRenderer psr = fxObj.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Mesh;
            psr.mesh = GetSharedSphereMesh();
            psr.sharedMaterial = CreateUrpParticleMat(new Color(1f, 0.55f, 0.12f, 1f));

            ps.Play();
            Destroy(fxObj, 2.2f);
        }

        private void BuildFuseSparks()
        {
            GameObject sparkObj = new GameObject("FuseSparks");
            sparkObj.transform.SetParent(transform, false);
            sparkObj.transform.localPosition = new Vector3(0f, 0.26f, 0f);

            fuseSparks = sparkObj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = fuseSparks.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.35f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 3.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.065f);
            main.gravityModifier = 0.8f;
            main.startColor = new Color(1f, 0.82f, 0.25f, 1f);

            ParticleSystem.EmissionModule em = fuseSparks.emission;
            em.rateOverTime = 28f;

            ParticleSystem.ShapeModule shape = fuseSparks.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = 0.03f;

            ParticleSystemRenderer psr = sparkObj.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Mesh;
            psr.mesh = GetSharedSphereMesh();
            psr.sharedMaterial = CreateUrpParticleMat(new Color(1f, 0.85f, 0.28f, 1f));
        }

        private static Mesh sharedSphereMesh;
        private static Mesh GetSharedSphereMesh()
        {
            if (sharedSphereMesh != null)
                return sharedSphereMesh;
            GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sharedSphereMesh = tmp.GetComponent<MeshFilter>()?.sharedMesh;
            Destroy(tmp);
            return sharedSphereMesh;
        }

        private static Material CreateUrpParticleMat(Color color)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Universal Render Pipeline/Lit")
                    ?? Shader.Find("Sprites/Default");
            Material m = new Material(s);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            m.color = color;
            return m;
        }

        private void BuildAudio()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.spatialBlend = 0.7f;
            audioSource.minDistance = 2f;
            audioSource.maxDistance = 22f;
            audioSource.loop = true;

            fuseClip = CreateFuseHissClip();
            audioSource.clip = fuseClip;
            audioSource.volume = 0.28f;
            audioSource.Play();
        }

        private static AudioClip CreateFuseHissClip()
        {
            const int sr = 22050;
            int len = sr / 2;
            float[] samples = new float[len];
            System.Random rng = new System.Random(101);
            for (int i = 0; i < len; i++)
                samples[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.25f;

            AudioClip clip = AudioClip.Create("ProceduralFuseHiss", len, 1, sr, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip CreateBoomClip()
        {
            const int sr = 44100;
            const float dur = 0.85f;
            int len = Mathf.CeilToInt(sr * dur);
            float[] samples = new float[len];
            System.Random rng = new System.Random(777);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                float env = Mathf.Exp(-t * 4.2f);
                float sub = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(95f, 28f, t / dur) * t) * 0.85f;
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = Mathf.Lerp(lp, noise, 0.08f);
                samples[i] = Mathf.Clamp((sub + lp * 1.4f) * env, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("ProceduralTntBoom", len, 1, sr, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}

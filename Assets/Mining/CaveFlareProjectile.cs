using UnityEngine;

namespace Archeology.Mining
{
    /// <summary>
    /// Throwable Cave Flare consumable that illuminates dark 32-meter excavation shafts
    /// with a warm flickering PointLight and gentle embers for <see cref="burnDuration"/> seconds.
    /// </summary>
    public class CaveFlareProjectile : MonoBehaviour
    {
        [Header("Flare Settings")]
        [SerializeField, Min(5f)] private float burnDuration = 90f;
        [SerializeField, Min(3f)] private float lightRange = 17f;
        [SerializeField, Min(1f)] private float lightIntensity = 18f;
        [SerializeField] private Color flareColor = new Color(1.0f, 0.52f, 0.14f, 1f);

        private float remaining;
        private Light flareLight;
        private ParticleSystem embers;

        private void Start()
        {
            remaining = burnDuration;

            GameObject lightObj = new GameObject("FlareLight");
            lightObj.transform.SetParent(transform, false);
            lightObj.transform.localPosition = new Vector3(0f, 0.18f, 0f);
            flareLight = lightObj.AddComponent<Light>();
            flareLight.type = LightType.Point;
            flareLight.color = flareColor;
            flareLight.range = lightRange;
            flareLight.intensity = lightIntensity;
            flareLight.shadows = LightShadows.None;

            GameObject sparkObj = new GameObject("FlareEmbers");
            sparkObj.transform.SetParent(transform, false);
            sparkObj.transform.localPosition = new Vector3(0f, 0.16f, 0f);
            embers = sparkObj.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = embers.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.06f);
            main.gravityModifier = -0.15f;
            main.startColor = flareColor;

            ParticleSystem.EmissionModule em = embers.emission;
            em.rateOverTime = 16f;

            ParticleSystemRenderer psr = sparkObj.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Mesh;
            GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            psr.mesh = tmp.GetComponent<MeshFilter>()?.sharedMesh;
            Destroy(tmp);
            Shader s = Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Universal Render Pipeline/Lit")
                    ?? Shader.Find("Sprites/Default");
            if (s != null)
            {
                Material m = new Material(s);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", flareColor);
                m.color = flareColor;
                psr.sharedMaterial = m;
            }
        }

        private void Update()
        {
            remaining -= Time.deltaTime;
            if (flareLight != null)
            {
                float flicker = 0.90f + 0.15f * Mathf.Sin(Time.time * 19f) * Mathf.Cos(Time.time * 7.3f);
                float fadeOut = Mathf.Clamp01(remaining / 5f);
                flareLight.intensity = lightIntensity * flicker * fadeOut;
            }

            if (remaining <= 0f)
            {
                Destroy(gameObject);
            }
        }
    }
}

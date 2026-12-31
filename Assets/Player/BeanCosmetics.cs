using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Archeology.Player
{
    public enum BeanHatType
    {
        None = 0,
        SantaHat = 1,
        TopHat = 2
    }

    public enum BeanEyewearType
    {
        None = 0,
        Eyeglass = 1,
        Monocle = 2
    }

    /// <summary>
    /// Stores the local player's cosmetic loadout (Hat, Eyewear, Bean Color) in PlayerPrefs
    /// and procedurally builds crisp, well-fitted 3D cosmetics onto any bean avatar.
    /// </summary>
    public static class BeanCosmetics
    {
        private const string PrefHatKey = "Archeology_Cosmetic_Hat";
        private const string PrefEyewearKey = "Archeology_Cosmetic_Eyewear";
        private const string PrefColorIndexKey = "Archeology_Cosmetic_ColorIndex";

        public static readonly Color[] BeanColorPalette =
        {
            new Color(0.28f, 0.85f, 0.42f, 1f), // 0 - Emerald
            new Color(0.95f, 0.42f, 0.18f, 1f), // 1 - Sunset Orange
            new Color(0.22f, 0.68f, 0.96f, 1f), // 2 - Sky Blue
            new Color(0.95f, 0.82f, 0.20f, 1f), // 3 - Royal Gold
            new Color(0.78f, 0.35f, 0.92f, 1f), // 4 - Amethyst Purple
            new Color(0.90f, 0.22f, 0.28f, 1f)  // 5 - Ruby Crimson
        };

        public static readonly string[] BeanColorNames =
        {
            "EMERALD", "ORANGE", "SKY", "GOLD", "PURPLE", "CRIMSON"
        };

        public static event Action OnLocalCosmeticsChanged;

        private static bool initialized;
        private static BeanHatType localHat;
        private static BeanEyewearType localEyewear;
        private static int localColorIndex = -1; // -1 = Auto team palette

        // Shared cached URP materials for procedural cosmetics (avoids material leaks)
        private static readonly Dictionary<string, Material> SharedMaterials = new Dictionary<string, Material>();

        public static BeanHatType LocalHat
        {
            get { EnsureLoaded(); return localHat; }
        }

        public static BeanEyewearType LocalEyewear
        {
            get { EnsureLoaded(); return localEyewear; }
        }

        /// <summary>-1 means automatic team palette color; 0..5 selects a custom bean color.</summary>
        public static int LocalColorIndex
        {
            get { EnsureLoaded(); return localColorIndex; }
        }

        public static void EnsureLoaded()
        {
            if (initialized)
                return;

            initialized = true;
            localHat = (BeanHatType)Mathf.Clamp(PlayerPrefs.GetInt(PrefHatKey, 0), 0, 2);
            localEyewear = (BeanEyewearType)Mathf.Clamp(PlayerPrefs.GetInt(PrefEyewearKey, 0), 0, 2);
            localColorIndex = Mathf.Clamp(PlayerPrefs.GetInt(PrefColorIndexKey, -1), -1, BeanColorPalette.Length - 1);
        }

        public static void SetLocalHat(BeanHatType hat)
        {
            EnsureLoaded();
            if (localHat == hat)
                return;

            localHat = hat;
            PlayerPrefs.SetInt(PrefHatKey, (int)localHat);
            PlayerPrefs.Save();
            OnLocalCosmeticsChanged?.Invoke();
        }

        public static void SetLocalEyewear(BeanEyewearType eyewear)
        {
            EnsureLoaded();
            if (localEyewear == eyewear)
                return;

            localEyewear = eyewear;
            PlayerPrefs.SetInt(PrefEyewearKey, (int)localEyewear);
            PlayerPrefs.Save();
            OnLocalCosmeticsChanged?.Invoke();
        }

        public static void SetLocalColorIndex(int colorIndex)
        {
            EnsureLoaded();
            int clamped = Mathf.Clamp(colorIndex, -1, BeanColorPalette.Length - 1);
            if (localColorIndex == clamped)
                return;

            localColorIndex = clamped;
            PlayerPrefs.SetInt(PrefColorIndexKey, localColorIndex);
            PlayerPrefs.Save();
            OnLocalCosmeticsChanged?.Invoke();
        }

        public static Color ResolveColor(int colorIndex, int fallbackOwnerId)
        {
            if (colorIndex >= 0 && colorIndex < BeanColorPalette.Length)
                return BeanColorPalette[colorIndex];

            return BeanColorPalette[Mathf.Abs(fallbackOwnerId) % BeanColorPalette.Length];
        }

        /// <summary>
        /// Rebuilds the 3D Hat &amp; Eyewear visuals under <paramref name="visualRoot"/>.
        /// </summary>
        public static void ApplyCosmeticsToAvatar(Transform visualRoot, BeanHatType hat, BeanEyewearType eyewear, bool shadowsOnlyForLocal = false)
        {
            if (visualRoot == null)
                return;

            Transform existing = visualRoot.Find("CosmeticsAnchor");
            if (existing != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(existing.gameObject);
                else UnityEngine.Object.DestroyImmediate(existing.gameObject);
            }

            if (hat == BeanHatType.None && eyewear == BeanEyewearType.None)
                return;

            GameObject anchorObj = new GameObject("CosmeticsAnchor");
            Transform anchor = anchorObj.transform;
            anchor.SetParent(visualRoot, false);
            anchor.localPosition = Vector3.zero;
            anchor.localRotation = Quaternion.identity;
            anchor.localScale = Vector3.one;

            switch (hat)
            {
                case BeanHatType.SantaHat:
                    BuildSantaHat(anchor);
                    break;
                case BeanHatType.TopHat:
                    BuildTopHat(anchor);
                    break;
            }

            switch (eyewear)
            {
                case BeanEyewearType.Eyeglass:
                    BuildEyeglass(anchor);
                    break;
                case BeanEyewearType.Monocle:
                    BuildMonocle(anchor);
                    break;
            }

            if (shadowsOnlyForLocal)
            {
                MeshRenderer[] renderers = anchor.GetComponentsInChildren<MeshRenderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                    renderers[i].shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
        }

        private static void BuildSantaHat(Transform parent)
        {
            Material redMat = GetSharedMaterial("SantaRed", new Color(0.82f, 0.11f, 0.13f, 1f), 0.18f, 0f);
            Material whiteFurMat = GetSharedMaterial("SantaFur", new Color(0.97f, 0.96f, 0.94f, 1f), 0.10f, 0f);

            GameObject hatRoot = new GameObject("SantaHat");
            hatRoot.transform.SetParent(parent, false);
            hatRoot.transform.localPosition = new Vector3(0f, 0.85f, -0.02f);
            hatRoot.transform.localRotation = Quaternion.Euler(-8f, 0f, -6f);

            // Fluffy white fur trim ring around the bean's head
            const int puffCount = 12;
            for (int i = 0; i < puffCount; i++)
            {
                float angle = (i / (float)puffCount) * Mathf.PI * 2f;
                Vector3 puffPos = new Vector3(Mathf.Cos(angle) * 0.37f, 0.04f, Mathf.Sin(angle) * 0.37f);
                CreatePart(PrimitiveType.Sphere, $"FurPuff_{i}", hatRoot.transform,
                    puffPos, Vector3.zero, new Vector3(0.22f, 0.17f, 0.22f), whiteFurMat);
            }

            // Tapered curved red Santa cap segments
            CreatePart(PrimitiveType.Sphere, "CapBase", hatRoot.transform,
                new Vector3(0f, 0.16f, 0f), Vector3.zero, new Vector3(0.70f, 0.42f, 0.70f), redMat);
            CreatePart(PrimitiveType.Sphere, "CapMid", hatRoot.transform,
                new Vector3(0.05f, 0.34f, -0.04f), new Vector3(-12f, 0f, -12f), new Vector3(0.50f, 0.42f, 0.50f), redMat);
            CreatePart(PrimitiveType.Sphere, "CapUpper", hatRoot.transform,
                new Vector3(0.14f, 0.50f, -0.10f), new Vector3(-25f, 0f, -26f), new Vector3(0.32f, 0.36f, 0.32f), redMat);
            CreatePart(PrimitiveType.Sphere, "CapTip", hatRoot.transform,
                new Vector3(0.27f, 0.56f, -0.17f), new Vector3(-35f, 0f, -55f), new Vector3(0.20f, 0.26f, 0.20f), redMat);

            // Fluffy white pom-pom hanging off the tip
            CreatePart(PrimitiveType.Sphere, "PomPom", hatRoot.transform,
                new Vector3(0.38f, 0.51f, -0.22f), Vector3.zero, new Vector3(0.22f, 0.22f, 0.22f), whiteFurMat);
        }

        private static void BuildTopHat(Transform parent)
        {
            Material blackSilkMat = GetSharedMaterial("TopHatBlack", new Color(0.09f, 0.09f, 0.11f, 1f), 0.55f, 0.08f);
            Material goldBandMat = GetSharedMaterial("TopHatGold", new Color(0.88f, 0.68f, 0.22f, 1f), 0.75f, 0.80f);

            GameObject hatRoot = new GameObject("TopHat");
            hatRoot.transform.SetParent(parent, false);
            hatRoot.transform.localPosition = new Vector3(0f, 0.88f, 0f);
            hatRoot.transform.localRotation = Quaternion.Euler(-6f, 0f, 5f);

            // Wide classic brim
            CreatePart(PrimitiveType.Cylinder, "Brim", hatRoot.transform,
                new Vector3(0f, 0.02f, 0f), Vector3.zero, new Vector3(0.96f, 0.032f, 0.96f), blackSilkMat);

            // Gold ribbon band
            CreatePart(PrimitiveType.Cylinder, "RibbonBand", hatRoot.transform,
                new Vector3(0f, 0.10f, 0f), Vector3.zero, new Vector3(0.63f, 0.06f, 0.63f), goldBandMat);

            // Tall glossy crown
            CreatePart(PrimitiveType.Cylinder, "Crown", hatRoot.transform,
                new Vector3(0f, 0.34f, 0f), Vector3.zero, new Vector3(0.60f, 0.32f, 0.60f), blackSilkMat);
        }

        private static void BuildEyeglass(Transform parent)
        {
            Material frameMat = GetSharedMaterial("EyeglassFrame", new Color(0.16f, 0.12f, 0.10f, 1f), 0.60f, 0.35f);
            Material lensMat = GetSharedMaterial("EyeglassLens", new Color(0.68f, 0.88f, 0.98f, 0.36f), 0.92f, 0.05f, transparent: true);

            GameObject glassRoot = new GameObject("CyclopsEyeglass");
            glassRoot.transform.SetParent(parent, false);
            glassRoot.transform.localPosition = new Vector3(0f, 0.42f, 0.50f);

            // Circular frame around the big cyclops eye
            const int segs = 16;
            const float rx = 0.27f;
            const float ry = 0.22f;
            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                Vector3 p0 = new Vector3(Mathf.Cos(a0) * rx, Mathf.Sin(a0) * ry, 0.04f);
                Vector3 p1 = new Vector3(Mathf.Cos(a1) * rx, Mathf.Sin(a1) * ry, 0.04f);
                Vector3 mid = (p0 + p1) * 0.5f;
                Vector3 dir = p1 - p0;
                float len = dir.magnitude;

                GameObject seg = CreatePart(PrimitiveType.Cube, $"FrameSeg_{i}", glassRoot.transform,
                    mid, Vector3.zero, new Vector3(len + 0.015f, 0.036f, 0.042f), frameMat);
                seg.transform.localRotation = Quaternion.FromToRotation(Vector3.right, dir.normalized);
            }

            // Semi-transparent tinted glass lens
            CreatePart(PrimitiveType.Cylinder, "Lens", glassRoot.transform,
                new Vector3(0f, 0f, 0.045f), new Vector3(90f, 0f, 0f), new Vector3(0.50f, 0.008f, 0.41f), lensMat);

            // Temple arms curving back along both sides of the bean's head
            CreatePart(PrimitiveType.Cube, "ArmLeft", glassRoot.transform,
                new Vector3(-0.42f, 0.01f, -0.22f), new Vector3(0f, 24f, 0f), new Vector3(0.036f, 0.036f, 0.62f), frameMat);
            CreatePart(PrimitiveType.Cube, "ArmRight", glassRoot.transform,
                new Vector3(0.42f, 0.01f, -0.22f), new Vector3(0f, -24f, 0f), new Vector3(0.036f, 0.036f, 0.62f), frameMat);
        }

        private static void BuildMonocle(Transform parent)
        {
            Material goldMat = GetSharedMaterial("MonocleGold", new Color(0.92f, 0.74f, 0.24f, 1f), 0.85f, 0.90f);
            Material lensMat = GetSharedMaterial("MonocleLens", new Color(0.76f, 0.92f, 1.0f, 0.30f), 0.95f, 0.05f, transparent: true);

            GameObject monocleRoot = new GameObject("CyclopsMonocle");
            monocleRoot.transform.SetParent(parent, false);
            monocleRoot.transform.localPosition = new Vector3(0f, 0.42f, 0.50f);

            // Polished golden rim ring
            const int segs = 16;
            const float rx = 0.255f;
            const float ry = 0.215f;
            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                Vector3 p0 = new Vector3(Mathf.Cos(a0) * rx, Mathf.Sin(a0) * ry, 0.045f);
                Vector3 p1 = new Vector3(Mathf.Cos(a1) * rx, Mathf.Sin(a1) * ry, 0.045f);
                Vector3 mid = (p0 + p1) * 0.5f;
                Vector3 dir = p1 - p0;
                float len = dir.magnitude;

                GameObject seg = CreatePart(PrimitiveType.Cube, $"RimSeg_{i}", monocleRoot.transform,
                    mid, Vector3.zero, new Vector3(len + 0.012f, 0.030f, 0.032f), goldMat);
                seg.transform.localRotation = Quaternion.FromToRotation(Vector3.right, dir.normalized);
            }

            // Monocle glass lens
            CreatePart(PrimitiveType.Cylinder, "MonocleLens", monocleRoot.transform,
                new Vector3(0f, 0f, 0.048f), new Vector3(90f, 0f, 0f), new Vector3(0.47f, 0.007f, 0.39f), lensMat);

            // Delicate beaded golden chain draping down the right cheek of the bean
            for (int i = 0; i < 8; i++)
            {
                float t = i / 7f;
                float x = Mathf.Lerp(0.26f, 0.48f, t);
                float y = -0.04f - t * 0.44f - Mathf.Sin(t * Mathf.PI) * 0.05f;
                float z = Mathf.Lerp(0.03f, -0.30f, t);
                CreatePart(PrimitiveType.Sphere, $"ChainLink_{i}", monocleRoot.transform,
                    new Vector3(x, y, z), Vector3.zero, Vector3.one * 0.028f, goldMat);
            }
        }

        private static GameObject CreatePart(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;

            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(col);
                else UnityEngine.Object.DestroyImmediate(col);
            }

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null)
                mr.sharedMaterial = mat;

            return go;
        }

        private static Material GetSharedMaterial(string key, Color color, float smoothness, float metallic, bool transparent = false)
        {
            if (SharedMaterials.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = new Material(shader);
            mat.name = $"Cosmetic_{key}";

            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", color);
            mat.color = color;
            if (mat.HasProperty("_Smoothness"))
                mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", metallic);

            if (transparent)
            {
                if (mat.HasProperty("_Surface"))
                    mat.SetFloat("_Surface", 1f);
                if (mat.HasProperty("_Blend"))
                    mat.SetFloat("_Blend", 0f);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
            }

            SharedMaterials[key] = mat;
            return mat;
        }
    }
}

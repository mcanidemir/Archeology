using Archeology.Shop;
using Archeology.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Interactive Courtyard Wardrobe placed right next to the Market Shops.
    /// Players press [E] while looking at it to open the Bean Customization Menu in-game.
    /// Auto-spawns itself beside the shops at runtime if not already baked into the scene.
    /// </summary>
    public class WardrobeInteractable : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureCourtyardWardrobeExists()
        {
            if (FindFirstObjectByType<WardrobeInteractable>() != null)
                return;

            // Locate the Market Shops in the North Excavation Courtyard and place the Wardrobe right next to them
            ShopStall[] stalls = FindObjectsByType<ShopStall>(FindObjectsSortMode.None);
            Vector3 spawnPos;
            Quaternion spawnRot;

            if (stalls != null && stalls.Length > 0)
            {
                // Find the north-most shop stall (DIG PERMITS, largest Z) and place the Wardrobe
                // at the north end of the travertine promenade right beside it, flush in front of YardWall_North.
                ShopStall northStall = stalls[0];
                for (int i = 1; i < stalls.Length; i++)
                {
                    if (stalls[i].transform.position.z > northStall.transform.position.z)
                        northStall = stalls[i];
                }

                // DIG PERMITS is at (-13.0, 0.24, 59.5); CourtyardRoad_Main is at X = -5.5; YardWall_North inner face is Z = 67.45
                spawnPos = northStall.transform.position + new Vector3(7.5f, 0f, 7.3f);
                spawnRot = Quaternion.Euler(0f, 180f, 0f);
            }
            else
            {
                // Fallback courtyard coordinates at the north end of CourtyardRoad_Main facing South
                spawnPos = new Vector3(-5.5f, 0.24f, 66.8f);
                spawnRot = Quaternion.Euler(0f, 180f, 0f);
            }

            BuildWardrobeObject(spawnPos, spawnRot);
        }

        public string GetPromptText()
        {
            return "[E] Open Wardrobe (Customize Bean)";
        }

        public void OpenWardrobe()
        {
            CustomizationUI.EnsureExists().OpenFromWardrobe();
        }

        private static GameObject BuildWardrobeObject(Vector3 worldPos, Quaternion worldRot)
        {
            GameObject root = new GameObject("Courtyard_Wardrobe");
            root.transform.SetPositionAndRotation(worldPos, worldRot);

            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material woodMat = MakeMat(litShader, new Color(0.36f, 0.20f, 0.11f, 1f), 0.35f, 0.05f);
            Material darkWoodMat = MakeMat(litShader, new Color(0.24f, 0.13f, 0.07f, 1f), 0.28f, 0.05f);
            Material brassMat = MakeMat(litShader, new Color(0.86f, 0.68f, 0.24f, 1f), 0.80f, 0.85f);
            Material mirrorMat = MakeMat(litShader, new Color(0.74f, 0.84f, 0.90f, 1f), 0.96f, 0.75f);

            // Main cabinet body
            CreateBox("CabinetBody", root.transform, new Vector3(0f, 1.45f, 0f), new Vector3(2.2f, 2.9f, 1.05f), woodMat, true);
            // Ornate base plinth
            CreateBox("BasePlinth", root.transform, new Vector3(0f, 0.12f, 0f), new Vector3(2.38f, 0.24f, 1.18f), darkWoodMat, true);
            // Ornate crown cornice
            CreateBox("CrownCornice", root.transform, new Vector3(0f, 2.98f, 0.04f), new Vector3(2.44f, 0.22f, 1.24f), darkWoodMat, false);
            CreateBox("CrownGoldTrim", root.transform, new Vector3(0f, 2.86f, 0.56f), new Vector3(2.34f, 0.07f, 0.08f), brassMat, false);

            // Double paneled doors on +Z front
            CreateBox("LeftDoor", root.transform, new Vector3(-0.52f, 1.48f, 0.54f), new Vector3(0.96f, 2.42f, 0.06f), darkWoodMat, false);
            CreateBox("RightDoor", root.transform, new Vector3(0.52f, 1.48f, 0.54f), new Vector3(0.96f, 2.42f, 0.06f), darkWoodMat, false);

            // Full-length mirror panels inset on both doors
            CreateBox("LeftMirror", root.transform, new Vector3(-0.52f, 1.56f, 0.575f), new Vector3(0.68f, 1.78f, 0.02f), mirrorMat, false);
            CreateBox("RightMirror", root.transform, new Vector3(0.52f, 1.56f, 0.575f), new Vector3(0.68f, 1.78f, 0.02f), mirrorMat, false);

            // Brass door handles
            CreateBox("LeftHandle", root.transform, new Vector3(-0.10f, 1.38f, 0.60f), new Vector3(0.06f, 0.24f, 0.08f), brassMat, false);
            CreateBox("RightHandle", root.transform, new Vector3(0.10f, 1.38f, 0.60f), new Vector3(0.06f, 0.24f, 0.08f), brassMat, false);

            // Overhead World-Space Signboard (ZTest LEqual via uGUI Canvas, matching the 4 Market Shops!)
            GameObject signGroup = new GameObject("OverheadSign");
            signGroup.transform.SetParent(root.transform, false);
            signGroup.transform.localPosition = new Vector3(0f, 3.55f, 0.22f);

            CreateBox("SignFrame", signGroup.transform, Vector3.zero, new Vector3(2.55f, 0.72f, 0.16f), brassMat, false);
            CreateBox("SignBoard", signGroup.transform, new Vector3(0f, 0f, 0.02f), new Vector3(2.38f, 0.56f, 0.14f), darkWoodMat, false);

            GameObject canvasObj = new GameObject("SignCanvas");
            canvasObj.transform.SetParent(signGroup.transform, false);
            canvasObj.transform.localPosition = new Vector3(0f, 0f, 0.10f);
            canvasObj.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            canvasObj.transform.localScale = Vector3.one * 0.009f;

            Canvas worldCanvas = canvasObj.AddComponent<Canvas>();
            worldCanvas.renderMode = RenderMode.WorldSpace;
            RectTransform cRt = canvasObj.GetComponent<RectTransform>();
            cRt.sizeDelta = new Vector2(260f, 60f);

            GameObject textObj = new GameObject("SignText");
            textObj.transform.SetParent(canvasObj.transform, false);
            Text signText = textObj.AddComponent<Text>();
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font != null) signText.font = font;
            signText.text = "WARDROBE";
            signText.fontSize = 38;
            signText.fontStyle = FontStyle.Bold;
            signText.alignment = TextAnchor.MiddleCenter;
            signText.color = new Color(0.98f, 0.85f, 0.45f, 1f);
            RectTransform tRt = signText.rectTransform;
            tRt.anchorMin = Vector2.zero;
            tRt.anchorMax = Vector2.one;
            tRt.offsetMin = Vector2.zero;
            tRt.offsetMax = Vector2.zero;

            root.AddComponent<WardrobeInteractable>();
            return root;
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            if (!keepCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
            }
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private static Material MakeMat(Shader shader, Color color, float smoothness, float metallic)
        {
            Material m = new Material(shader);
            m.color = color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            return m;
        }
    }
}

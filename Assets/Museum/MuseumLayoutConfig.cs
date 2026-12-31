using UnityEngine;

namespace Archeology.Museum
{
    /// <summary>
    /// Data-driven configuration for the Grand Archeology Museum (Musée d'Orsay + AMNH style).
    /// Swap any Material, modular Prefab, or dimension in the Inspector, then run
    /// Tools > Archeology > Build Grand Museum in Scene to regenerate cleanly.
    /// </summary>
    [CreateAssetMenu(fileName = "DefaultMuseumConfig", menuName = "Archeology/Museum Layout Config")]
    public class MuseumLayoutConfig : ScriptableObject
    {
        [Header("Gameplay & Layer Setup")]
        [Tooltip("Layer assigned to all walkable floors, stairs, and balconies (6 = Ground in Archeology).")]
        public int walkableGroundLayer = 6;
        [Tooltip("Center world position where the Grand Museum root is placed.")]
        public Vector3 museumOrigin = Vector3.zero;
        [Tooltip("Move the scene Player and FishNet spawn points into the Grand Nave promenade on build.")]
        public bool repositionPlayerAndSpawns = true;

        [Header("Architectural Dimensions (Meters)")]
        public float naveWidth = 28f;
        public float naveLength = 48f;
        public float wallHeight = 12.7f;
        public float floor2Height = 5.45f;
        public float floor3Height = 10.5f;
        public float wingLength = 27f;
        public float wingWidth = 16.5f;
        public float wingWallHeight = 10.8f;

        [Header("Center T-Rex / Hero Exhibit Frame")]
        public Vector2 heroExhibitFrameSize = new Vector2(10.6f, 16.6f);

        [Header("Swappable Modular Prefabs (Replace with Custom Models Anytime)")]
        public GameObject columnPrefab;
        public GameObject marketStallPrefab;
        public GameObject displayPedestalPrefab;
        public GameObject cleaningStationPrefab;
        public GameObject diggableDirtPatchPrefab;

        [Header("URP Architectural Materials (Warm Parisian Limestone Default)")]
        public Material limestoneMain;
        public Material limestoneTrim;
        public Material marbleFloor;
        public Material travertineRoad;
        public Material wroughtIron;
        public Material gildedBrass;
        public Material skylightGlass;
        public Material courtyardSand;
        public Material woodTimber;
        public Material[] marketAwningMaterials;
    }
}

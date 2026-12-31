using System;
using UnityEngine;
using UnityEngine.Events;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Museum display pedestal that showcases cleaned artifacts from <see cref="PlayerInventory"/>
    /// with optional turntable spin and gentle bobbing.
    /// </summary>
    public class DisplayPedestal : MonoBehaviour
    {
        [Header("Display Settings")]
        [SerializeField] private Transform displayAnchor;
        [SerializeField] private GameObject defaultArtifactPrefab;
        [SerializeField, Min(0.1f)] private float displayScale = 0.42f;
        [SerializeField] private float spinSpeed = 28f;
        [SerializeField, Min(0f)] private float bobAmplitude = 0.035f;
        [SerializeField, Min(0f)] private float bobFrequency = 1.6f;
        [SerializeField] private bool allowTakeBack = true;

        [Header("Audio")]
        [SerializeField, Range(0f, 1f)] private float audioVolume = 0.6f;

        [Header("Events")]
        [SerializeField] private UnityEvent onArtifactPlaced;
        [SerializeField] private UnityEvent onArtifactRemoved;

        public bool HasArtifact => displayedObject != null;
        public InventoryItem DisplayedItem => displayedItem;

        public event Action<InventoryItem> ArtifactPlaced;
        public event Action<InventoryItem> ArtifactRemoved;

        // Global static events so NetworkPlayerAvatar replicates pedestal showcase state to all players
        public static event Action<Vector3, string> OnAnyPedestalPlaced;
        public static event Action<Vector3> OnAnyPedestalRemoved;
        // Fired when a local player places an item: (pedestal, item, isFirstTimeForThisItem)
        public static event Action<DisplayPedestal, InventoryItem, bool> OnAnyPedestalShowcaseAwarded;

        private InventoryItem displayedItem;
        private GameObject displayedObject;
        private Vector3 anchorRestLocalPos;
        private float displayStartTime;

        private AudioSource audioSource;
        private AudioClip placeClip;

        private void Awake()
        {
            if (displayAnchor == null)
                displayAnchor = transform.Find("DisplayAnchor");

            if (displayAnchor != null)
                anchorRestLocalPos = displayAnchor.localPosition;

            EnsureAudioSource();
        }

        private void OnDestroy()
        {
            if (placeClip != null) Destroy(placeClip);
        }

        private void Update()
        {
            if (displayedObject == null || displayAnchor == null)
                return;

            if (Mathf.Abs(spinSpeed) > 0.01f)
            {
                displayedObject.transform.Rotate(Vector3.up, spinSpeed * Time.deltaTime, Space.World);
            }

            if (bobAmplitude > 0f && bobFrequency > 0f)
            {
                float bob = Mathf.Sin((Time.time - displayStartTime) * bobFrequency) * bobAmplitude;
                displayAnchor.localPosition = anchorRestLocalPos + new Vector3(0f, bob, 0f);
            }
        }

        /// <summary>
        /// Places the player's first clean artifact onto the pedestal if empty,
        /// or returns the currently showcased artifact back to inventory if occupied.
        /// </summary>
        public bool PlaceSpecificCleanItem(PlayerInventory inventory, InventoryItem chosenItem)
        {
            if (inventory == null || chosenItem == null || displayedObject != null || !chosenItem.IsClean)
                return false;

            if (!inventory.RemoveItem(chosenItem))
                return false;

            PlaceCleanArtifact(chosenItem);
            return true;
        }

        public bool TryInteract(PlayerInventory inventory)
        {
            if (inventory == null)
                return false;

            if (displayedObject == null)
            {
                if (!inventory.TryTakeFirstCleanItem(out InventoryItem cleanItem))
                    return false;

                PlaceCleanArtifact(cleanItem);
                return true;
            }

            if (!allowTakeBack || inventory.IsFull)
                return false;

            InventoryItem removed = displayedItem;
            Destroy(displayedObject);
            displayedObject = null;
            displayedItem = null;

            if (displayAnchor != null)
                displayAnchor.localPosition = anchorRestLocalPos;

            inventory.TryAddItem(removed);
            ArtifactRemoved?.Invoke(removed);
            onArtifactRemoved?.Invoke();
            OnAnyPedestalRemoved?.Invoke(transform.position);
            return true;
        }

        public string GetPromptText(PlayerInventory inventory)
        {
            if (displayedObject != null)
            {
                string label = displayedItem != null ? displayedItem.DisplayName : "Artifact";
                return allowTakeBack
                    ? $"Showcasing {label}  |  [E] Take Back"
                    : $"Showcasing {label}";
            }

            if (inventory != null && inventory.CleanCount > 0)
                return "[E] Showcase Clean Cube on Pedestal";

            if (inventory != null && inventory.DirtyCount > 0)
                return "Display Pedestal (Clean your cube at the Cleaning Station first)";

            return "Display Pedestal (Collect & clean a cube to showcase it here)";
        }

        private void PlaceCleanArtifact(InventoryItem item)
        {
            displayedItem = item;
            displayStartTime = Time.time;

            Transform parent = displayAnchor != null ? displayAnchor : transform;
            if (displayAnchor != null)
                displayAnchor.localPosition = anchorRestLocalPos;

            GameObject prefabToUse = item.SourcePrefab != null
                ? item.SourcePrefab
                : Resources.Load<GameObject>($"Artifacts/Artifact_{item.Rarity}");
            GameObject instance;
            if (prefabToUse != null)
            {
                instance = Instantiate(prefabToUse, parent);
            }
            else
            {
                instance = GameObject.CreatePrimitive(PrimitiveType.Cube);
                instance.transform.SetParent(parent, false);
            }

            instance.name = $"Showcased_{item.DisplayName}";
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.Euler(15f, 35f, 10f);
            instance.transform.localScale = Vector3.one * displayScale;

            if (item.ArtifactMaterial != null)
            {
                MeshRenderer renderer = instance.GetComponent<MeshRenderer>();
                if (renderer != null)
                    renderer.sharedMaterial = item.ArtifactMaterial;
            }

            // Apply rarity material, freeze Rigidbody, and hide all dirt clumps since this is a cleaned artifact
            CollectibleArtifact artifact = instance.GetComponent<CollectibleArtifact>();
            if (artifact != null)
            {
                artifact.SetOnCleaningStation(true);
                artifact.ConfigureRarity(item.Rarity, item.DisplayName, enablePhysics: false);
                artifact.ApplyDirtMask(item.DirtPartRemaining);
            }
            else
            {
                MeshRenderer renderer = instance.GetComponent<MeshRenderer>();
                if (renderer != null)
                    renderer.sharedMaterial = CollectibleArtifact.GetSharedRarityMaterial(item.Rarity);
            }

            Rigidbody showcaseRb = instance.GetComponent<Rigidbody>();
            if (showcaseRb != null)
            {
                showcaseRb.isKinematic = true;
                showcaseRb.useGravity = false;
            }

            // Disable colliders on the showcase copy so player interacts cleanly with the pedestal itself
            Collider[] colliders = instance.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                colliders[i].enabled = false;
            }

            displayedObject = instance;
            PlayPlaceSound();

            bool isFirstTime = !item.HasPaidShowcaseBonus;
            if (isFirstTime)
                item.MarkShowcaseBonusPaid();

            ArtifactPlaced?.Invoke(item);
            onArtifactPlaced?.Invoke();
            OnAnyPedestalPlaced?.Invoke(transform.position, item.DisplayName);
            OnAnyPedestalShowcaseAwarded?.Invoke(this, item, isFirstTime);
        }

        /// <summary>
        /// Spawns a replicated clean showcase artifact on this pedestal for remote observers.
        /// </summary>
        public void ApplyNetworkPlace(string displayName, bool playSound)
        {
            if (displayedObject != null)
            {
                Destroy(displayedObject);
                displayedObject = null;
            }

            displayStartTime = Time.time;
            Transform parent = displayAnchor != null ? displayAnchor : transform;
            if (displayAnchor != null)
                displayAnchor.localPosition = anchorRestLocalPos;

            string label = string.IsNullOrEmpty(displayName) ? "Relic Cube" : displayName;
            ArtifactRarity parsedRarity = CollectibleArtifact.ParseRarityFromName(label);
            GameObject netPrefab = Resources.Load<GameObject>($"Artifacts/Artifact_{parsedRarity}") ?? defaultArtifactPrefab;

            GameObject instance = netPrefab != null
                ? Instantiate(netPrefab, parent)
                : GameObject.CreatePrimitive(PrimitiveType.Cube);

            if (netPrefab == null)
                instance.transform.SetParent(parent, false);

            displayedItem = new InventoryItem(label, netPrefab, Array.Empty<bool>(), null, null, hasPaidShowcaseBonus: true, rarity: parsedRarity);
            instance.name = $"Showcased_{label}";
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.Euler(15f, 35f, 10f);
            instance.transform.localScale = Vector3.one * displayScale;

            CollectibleArtifact artifact = instance.GetComponent<CollectibleArtifact>();
            if (artifact != null)
            {
                artifact.SetOnCleaningStation(true);
                artifact.ConfigureRarity(parsedRarity, label, enablePhysics: false);
                bool[] allClean = new bool[artifact.TotalDirtCount];
                artifact.ApplyDirtMask(allClean);
            }
            else
            {
                MeshRenderer mr = instance.GetComponent<MeshRenderer>();
                if (mr != null)
                    mr.sharedMaterial = CollectibleArtifact.GetSharedRarityMaterial(parsedRarity);
            }

            Rigidbody netRb = instance.GetComponent<Rigidbody>();
            if (netRb != null)
            {
                netRb.isKinematic = true;
                netRb.useGravity = false;
            }

            Collider[] colliders = instance.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
                colliders[i].enabled = false;

            displayedObject = instance;

            if (playSound)
                PlayPlaceSound();
        }

        public void ApplyNetworkRemove()
        {
            if (displayedObject != null)
            {
                Destroy(displayedObject);
                displayedObject = null;
            }
            displayedItem = null;
            if (displayAnchor != null)
                displayAnchor.localPosition = anchorRestLocalPos;
        }

        private void EnsureAudioSource()
        {
            if (audioSource == null)
            {
                audioSource = GetComponent<AudioSource>();
                if (audioSource == null)
                    audioSource = gameObject.AddComponent<AudioSource>();
            }

            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0.8f;
        }

        private void PlayPlaceSound()
        {
            EnsureAudioSource();
            if (placeClip == null)
                placeClip = CreatePlaceChimeClip();

            audioSource.pitch = 1f;
            audioSource.PlayOneShot(placeClip, audioVolume);
        }

        private static AudioClip CreatePlaceChimeClip()
        {
            const int sampleRate = 44100;
            const float duration = 0.28f;
            int count = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[count];

            for (int i = 0; i < count; i++)
            {
                float time = i / (float)sampleRate;
                float env = Mathf.Exp(-time * 10f) * Mathf.Min(1f, time * 120f);
                float tone1 = Mathf.Sin(2f * Mathf.PI * 523.25f * time); // C5
                float tone2 = Mathf.Sin(2f * Mathf.PI * 783.99f * time); // G5
                samples[i] = (tone1 * 0.45f + tone2 * 0.45f) * env * 0.55f;
            }

            AudioClip clip = AudioClip.Create("ProceduralPedestalPlace", count, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}

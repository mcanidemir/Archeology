using System.Collections.Generic;
using Archeology.Artifacts;
using Archeology.Debugging;
using Archeology.Shop;
using Archeology.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.Mining
{
    /// <summary>
    /// Detects when a player inside the excavation pit has no climbable/jumpable way back up
    /// (e.g., before unlocking the Climbing Rope Upgrade). Displays a warning popup allowing
    /// [R] emergency rescue back to Base at the cost of physically dropping 1/3 of their inventory.
    /// </summary>
    public class DigPitUnstuckSystem : MonoBehaviour
    {
        [Header("Stuck Detection")]
        [SerializeField, Min(1f)] private float minDepthBelowRim = 2.2f;
        [SerializeField, Min(1.5f)] private float diggableReachRadius = 3.6f;
        [SerializeField, Min(0.3f)] private float stuckConfirmSeconds = 1.4f;
        [SerializeField, Min(0.1f)] private float probeInterval = 0.25f;

        private readonly Collider[] digOverlapBuffer = new Collider[16];

        private PlayerMovement playerMovement;
        private PlayerInventory playerInventory;
        private PlayerInteraction playerInteraction;
        private DiggableDirtPatch[] cachedPatches;
        private float nextPatchRefreshTime;
        private float nextProbeTime;
        private float stuckTimer;
        private bool isStuckPopupActive;

        // UI Popup
        private GameObject popupRoot;
        private Text warningSubText;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoAttach()
        {
            PlayerMovement pm = FindFirstObjectByType<PlayerMovement>();
            if (pm != null && pm.GetComponent<DigPitUnstuckSystem>() == null)
            {
                pm.gameObject.AddComponent<DigPitUnstuckSystem>();
            }
        }

        private void Awake()
        {
            playerMovement = GetComponent<PlayerMovement>();
            playerInventory = GetComponent<PlayerInventory>();
            playerInteraction = GetComponent<PlayerInteraction>();
            BuildPopupUI();
        }

        private void OnDestroy()
        {
            if (popupRoot != null)
                Destroy(popupRoot.transform.root.gameObject);
        }

        private void Update()
        {
            if (playerMovement == null)
                return;

            bool gameplayActive = Cursor.lockState == CursorLockMode.Locked &&
                                  !ShopUI.IsAnyShopOpen &&
                                  !CustomizationUI.IsOpen &&
                                  !ArtifactPickerUI.IsOpen &&
                                  !InventoryUI.IsOpen &&
                                  !CheatMenu.IsOpen &&
                                  !CoopChatUI.IsTyping &&
                                  (playerInteraction == null || !playerInteraction.IsInCleaningMode);

            if (!gameplayActive)
            {
                SetPopupVisible(false);
                return;
            }

            // If player has unlocked the Climbing Rope Upgrade, they are never trapped!
            if (DigPitRopeSystem.Instance != null && DigPitRopeSystem.Instance.IsRopeUnlocked)
            {
                stuckTimer = 0f;
                SetPopupVisible(false);
                return;
            }

            if (Time.time >= nextProbeTime)
            {
                nextProbeTime = Time.time + probeInterval;
                bool trappedNow = EvaluateIfTrappedInPit();
                if (trappedNow)
                    stuckTimer += probeInterval;
                else
                    stuckTimer = 0f;
            }

            bool showPopup = stuckTimer >= stuckConfirmSeconds;
            SetPopupVisible(showPopup);

            if (showPopup && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
            {
                ExecuteReturnToBaseWithDropPenalty();
            }
        }

        /// <summary>
        /// Checks whether there is ANY diggable dirt within shovel reach around the player.
        /// As long as diggable dirt exists nearby, the player can carve stairs upward and is NOT stuck.
        /// Only returns true when deep inside the pit with zero diggable dirt within reach!
        /// </summary>
        private bool EvaluateIfTrappedInPit()
        {
            RefreshPatchesIfNeeded();
            if (cachedPatches == null || cachedPatches.Length == 0)
                return false;

            Vector3 pos = transform.position;
            DiggableDirtPatch insidePatch = null;
            float pitTopY = 0f;

            for (int i = 0; i < cachedPatches.Length; i++)
            {
                DiggableDirtPatch patch = cachedPatches[i];
                if (patch == null || !patch.gameObject.activeInHierarchy) continue;

                Vector3 local = patch.transform.InverseTransformPoint(pos);
                bool insideXZ = Mathf.Abs(local.x) <= patch.Width * 0.5f + 0.5f &&
                                Mathf.Abs(local.z) <= patch.Length * 0.5f + 0.5f;
                if (insideXZ)
                {
                    insidePatch = patch;
                    pitTopY = patch.transform.position.y + patch.Height;
                    break;
                }
            }

            if (insidePatch == null)
                return false;

            float feetY = pos.y - 1.0f;
            if (feetY >= pitTopY - minDepthBelowRim)
                return false;

            if (!playerMovement.IsGrounded)
                return stuckTimer > 0f;

            // Check if any DiggableDirtPatch chunk collider is within shovel reach around the player
            Vector3 checkCenter = pos + Vector3.up * 0.35f;
            int hitCount = Physics.OverlapSphereNonAlloc(checkCenter, diggableReachRadius, digOverlapBuffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = digOverlapBuffer[i];
                if (col == null) continue;
                if (col.GetComponentInParent<DiggableDirtPatch>() != null)
                {
                    // Diggable dirt is within reach — player can still dig a path out!
                    return false;
                }
            }

            // No diggable space around the player at all -> player is genuinely stuck!
            return true;
        }

        private void ExecuteReturnToBaseWithDropPenalty()
        {
            Vector3 stuckPos = transform.position;

            // Physically drop 1/3 of the player's inventory onto the pit floor where they were stuck
            if (playerInventory != null && playerInventory.Count > 0)
            {
                int dropCount = Mathf.Max(1, Mathf.FloorToInt(playerInventory.Count / 3f));
                List<InventoryItem> pool = new List<InventoryItem>(playerInventory.Items);

                for (int i = 0; i < dropCount && pool.Count > 0; i++)
                {
                    int pick = Random.Range(0, pool.Count);
                    InventoryItem victim = pool[pick];
                    pool.RemoveAt(pick);

                    if (playerInventory.RemoveItem(victim))
                    {
                        Vector3 spawnPos = stuckPos + new Vector3(Random.Range(-0.7f, 0.7f), 0.35f, Random.Range(-0.7f, 0.7f));
                        InventoryUI.SpawnDroppedWorldItem(victim, spawnPos);
                    }
                }
            }

            // Teleport safely back to Base (Courtyard Staging Plaza in front of the Dig Pit)
            Vector3 basePos = ResolveBaseReturnPosition();
            playerMovement.Teleport(basePos);
            stuckTimer = 0f;
            SetPopupVisible(false);
        }

        private Vector3 ResolveBaseReturnPosition()
        {
            CleaningStation station = FindFirstObjectByType<CleaningStation>();
            if (station != null)
            {
                Vector3 p = station.transform.position + station.transform.forward * 2.2f + Vector3.up * 1.15f;
                return p;
            }
            return new Vector3(7.0f, 1.45f, 29.5f);
        }

        private void RefreshPatchesIfNeeded()
        {
            if (cachedPatches != null && Time.time < nextPatchRefreshTime)
                return;

            nextPatchRefreshTime = Time.time + 2.5f;
            cachedPatches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
        }

        private void SetPopupVisible(bool visible)
        {
            isStuckPopupActive = visible;
            if (popupRoot != null && popupRoot.activeSelf != visible)
                popupRoot.SetActive(visible);

            if (visible && warningSubText != null && playerInventory != null)
            {
                int dropPreview = playerInventory.Count > 0 ? Mathf.Max(1, Mathf.FloorToInt(playerInventory.Count / 3f)) : 0;
                warningSubText.text = dropPreview > 0
                    ? $"WARNING: Doing this will drop 1/3 of your inventory ({dropPreview} item{(dropPreview == 1 ? "" : "s")})!"
                    : "WARNING: Doing this will drop 1/3 of your inventory!";
            }
        }

        private void BuildPopupUI()
        {
            GameObject canvasObj = new GameObject("UnstuckPopupCanvas");
            Canvas c = canvasObj.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 65;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            popupRoot = new GameObject("UnstuckWarningCard");
            popupRoot.transform.SetParent(canvasObj.transform, false);
            RectTransform rt = popupRoot.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 130f);
            rt.sizeDelta = new Vector2(620f, 92f);

            Image bg = popupRoot.AddComponent<Image>();
            bg.color = new Color(0.22f, 0.08f, 0.06f, 0.94f);
            Outline ol = popupRoot.AddComponent<Outline>();
            ol.effectColor = new Color(0.96f, 0.68f, 0.24f, 1f);
            ol.effectDistance = new Vector2(2f, -2f);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            GameObject mainObj = new GameObject("MainPrompt");
            mainObj.transform.SetParent(popupRoot.transform, false);
            Text mainTxt = mainObj.AddComponent<Text>();
            if (font != null) mainTxt.font = font;
            mainTxt.text = "YOU ARE STUCK!   Press [R] to go back to Base";
            mainTxt.fontSize = 22;
            mainTxt.fontStyle = FontStyle.Bold;
            mainTxt.color = new Color(1.0f, 0.90f, 0.50f, 1f);
            mainTxt.alignment = TextAnchor.MiddleCenter;
            RectTransform mRt = mainTxt.rectTransform;
            mRt.anchorMin = new Vector2(0f, 0.46f);
            mRt.anchorMax = new Vector2(1f, 0.96f);
            mRt.offsetMin = new Vector2(14f, 0f);
            mRt.offsetMax = new Vector2(-14f, 0f);

            GameObject warnObj = new GameObject("WarningPrompt");
            warnObj.transform.SetParent(popupRoot.transform, false);
            warningSubText = warnObj.AddComponent<Text>();
            if (font != null) warningSubText.font = font;
            warningSubText.text = "WARNING: Doing this will drop 1/3 of your inventory!";
            warningSubText.fontSize = 15;
            warningSubText.fontStyle = FontStyle.Bold;
            warningSubText.color = new Color(1.0f, 0.52f, 0.45f, 1f);
            warningSubText.alignment = TextAnchor.MiddleCenter;
            RectTransform wRt = warningSubText.rectTransform;
            wRt.anchorMin = new Vector2(0f, 0.06f);
            wRt.anchorMax = new Vector2(1f, 0.48f);
            wRt.offsetMin = new Vector2(14f, 0f);
            wRt.offsetMax = new Vector2(-14f, 0f);

            popupRoot.SetActive(false);
        }
    }
}

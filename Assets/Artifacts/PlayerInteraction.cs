using System;
using System.Collections.Generic;
using Archeology.Shop;
using Archeology.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Handles first-person look-at interactions for collecting uncovered <see cref="CollectibleArtifact"/>s
    /// and entering top-down cleaning mode at a <see cref="CleaningStation"/>.
    /// </summary>
    public class PlayerInteraction : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Camera playerCamera;
        [SerializeField] private PlayerInventory inventory;

        [Header("Interaction")]
        [SerializeField, Min(1f)] private float interactRange = 3.5f;
        [SerializeField] private LayerMask interactLayers = ~0;

        public string CurrentPrompt { get; private set; }
        public bool IsInCleaningMode => activeCleaningStation != null && activeCleaningStation.IsPlayerCleaning;
        public event Action<Vector3> ArtifactCollectedAtPosition;

        private readonly RaycastHit[] raycastBuffer = new RaycastHit[8];
        private CollectibleArtifact lookedAtArtifact;
        private CleaningStation lookedAtStation;
        private DisplayPedestal lookedAtPedestal;
        private DinosaurExhibit lookedAtDinoExhibit;
        private ShopStall lookedAtShop;
        private WardrobeInteractable lookedAtWardrobe;
        private CleaningStation activeCleaningStation;

        private void Awake()
        {
            if (playerCamera == null)
                playerCamera = Camera.main;

            if (inventory == null)
                inventory = GetComponent<PlayerInventory>();
        }

        private void Update()
        {
            if (activeCleaningStation != null)
            {
                if (activeCleaningStation.IsPlayerCleaning)
                {
                    CurrentPrompt = activeCleaningStation.GetPromptText(inventory);
                    return;
                }

                activeCleaningStation = null;
            }

            UpdateLookTarget();
            HandleInput();
        }

        private void UpdateLookTarget()
        {
            lookedAtArtifact = null;
            lookedAtStation = null;
            lookedAtPedestal = null;
            lookedAtDinoExhibit = null;
            lookedAtShop = null;
            lookedAtWardrobe = null;
            CurrentPrompt = string.Empty;

            if (playerCamera == null)
                return;

            Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
            int hitCount = Physics.RaycastNonAlloc(
                ray,
                raycastBuffer,
                interactRange,
                interactLayers,
                QueryTriggerInteraction.Ignore
            );

            float closestDist = float.MaxValue;
            int closestIdx = -1;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit candidate = raycastBuffer[i];
                if (candidate.collider == null || candidate.collider.transform.IsChildOf(transform))
                    continue;

                if (candidate.distance < closestDist)
                {
                    closestDist = candidate.distance;
                    closestIdx = i;
                }
            }

            if (closestIdx < 0)
                return;

            Collider hitCollider = raycastBuffer[closestIdx].collider;

            DinosaurExhibit dinoExhibit = hitCollider.GetComponentInParent<DinosaurExhibit>();
            if (dinoExhibit != null)
            {
                lookedAtDinoExhibit = dinoExhibit;
                CurrentPrompt = dinoExhibit.GetPromptText(inventory);
                return;
            }

            WardrobeInteractable wardrobe = hitCollider.GetComponentInParent<WardrobeInteractable>();
            if (wardrobe != null)
            {
                lookedAtWardrobe = wardrobe;
                CurrentPrompt = wardrobe.GetPromptText();
                return;
            }

            ShopStall shop = hitCollider.GetComponentInParent<ShopStall>();
            if (shop != null)
            {
                lookedAtShop = shop;
                CurrentPrompt = shop.GetPromptText();
                return;
            }

            CleaningStation station = hitCollider.GetComponentInParent<CleaningStation>();
            if (station != null)
            {
                lookedAtStation = station;
                CurrentPrompt = station.GetPromptText(inventory);
                return;
            }

            DisplayPedestal pedestal = hitCollider.GetComponentInParent<DisplayPedestal>();
            if (pedestal != null)
            {
                lookedAtPedestal = pedestal;
                CurrentPrompt = pedestal.GetPromptText(inventory);
                return;
            }

            CollectibleArtifact artifact = hitCollider.GetComponentInParent<CollectibleArtifact>();
            if (artifact != null && !artifact.IsOnCleaningStation)
            {
                lookedAtArtifact = artifact;
                if (inventory != null && inventory.IsFull)
                {
                    CurrentPrompt = "Inventory Full";
                }
                else
                {
                    string stateLabel = artifact.IsClean ? "Clean" : "Dirty";
                    CurrentPrompt = $"[E] Collect {artifact.DisplayName} ({stateLabel})";
                }
            }
        }

        private void HandleInput()
        {
            if (Keyboard.current == null || !Keyboard.current.eKey.wasPressedThisFrame)
                return;

            if (ShopUI.IsAnyShopOpen || ShopUI.LastClosedFrame == Time.frameCount ||
                CustomizationUI.IsOpen || CustomizationUI.LastClosedFrame == Time.frameCount ||
                ArtifactPickerUI.IsOpen || ArtifactPickerUI.LastClosedFrame == Time.frameCount ||
                InventoryUI.IsOpen || InventoryUI.LastClosedFrame == Time.frameCount ||
                CleaningStation.LastExitedCleaningFrame == Time.frameCount)
                return;

            if (lookedAtDinoExhibit != null)
            {
                lookedAtDinoExhibit.TryAssembleAllMatchingBones(inventory);
                CurrentPrompt = lookedAtDinoExhibit.GetPromptText(inventory);
                return;
            }

            if (lookedAtWardrobe != null)
            {
                lookedAtWardrobe.OpenWardrobe();
                return;
            }

            if (lookedAtShop != null)
            {
                lookedAtShop.OpenShop();
                return;
            }

            if (lookedAtStation != null)
            {
                if (!lookedAtStation.HasArtifact)
                {
                    if (inventory != null && inventory.DirtyCount > 0)
                    {
                        List<InventoryItem> dirtyList = new List<InventoryItem>();
                        for (int i = 0; i < inventory.Items.Count; i++)
                        {
                            if (!inventory.Items[i].IsClean)
                                dirtyList.Add(inventory.Items[i]);
                        }

                        CleaningStation targetStation = lookedAtStation;
                        ArtifactPickerUI.EnsureExists().Open(
                            "CHOOSE ARTIFACT TO CLEAN",
                            "Select a dirty relic from your satchel to place on the Cleaning Station.",
                            dirtyList,
                            forCleaningStation: true,
                            onSelected: chosen =>
                            {
                                if (targetStation != null && targetStation.TryEnterCleaningModeWithItem(gameObject, playerCamera, inventory, chosen))
                                {
                                    activeCleaningStation = targetStation;
                                    CurrentPrompt = activeCleaningStation.GetPromptText(inventory);
                                }
                            });
                    }
                }
                else if (lookedAtStation.TryEnterCleaningMode(gameObject, playerCamera, inventory))
                {
                    activeCleaningStation = lookedAtStation;
                    CurrentPrompt = activeCleaningStation.GetPromptText(inventory);
                }
            }
            else if (lookedAtPedestal != null)
            {
                if (!lookedAtPedestal.HasArtifact)
                {
                    if (inventory != null && inventory.CleanCount > 0)
                    {
                        List<InventoryItem> cleanList = new List<InventoryItem>();
                        for (int i = 0; i < inventory.Items.Count; i++)
                        {
                            if (inventory.Items[i].IsClean && !inventory.Items[i].IsDinosaurBone)
                                cleanList.Add(inventory.Items[i]);
                        }

                        DisplayPedestal targetPedestal = lookedAtPedestal;
                        ArtifactPickerUI.EnsureExists().Open(
                            "CHOOSE ARTIFACT TO SHOWCASE",
                            "Select a cleaned relic from your satchel to showcase on this pedestal.",
                            cleanList,
                            forCleaningStation: false,
                            onSelected: chosen =>
                            {
                                if (targetPedestal != null)
                                    targetPedestal.PlaceSpecificCleanItem(inventory, chosen);
                            });
                    }
                }
                else
                {
                    lookedAtPedestal.TryInteract(inventory);
                }
            }
            else if (lookedAtArtifact != null && inventory != null && !inventory.IsFull)
            {
                Vector3 collectedPos = lookedAtArtifact.transform.position;
                InventoryItem item = lookedAtArtifact.CreateInventoryItem();
                if (inventory.TryAddItem(item))
                {
                    Destroy(lookedAtArtifact.gameObject);
                    lookedAtArtifact = null;
                    ArtifactCollectedAtPosition?.Invoke(collectedPos);
                }
            }
        }
    }
}

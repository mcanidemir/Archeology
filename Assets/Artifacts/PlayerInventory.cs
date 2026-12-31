using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Player inventory holding collected artifacts (both dirty and cleaned).
    /// </summary>
    public class PlayerInventory : MonoBehaviour
    {
        [Header("Capacity")]
        [SerializeField, Min(1)] private int maxCapacity = 24;

        [Header("Events")]
        [SerializeField] private UnityEvent onInventoryChanged;

        private readonly List<InventoryItem> items = new List<InventoryItem>();

        public IReadOnlyList<InventoryItem> Items => items;
        public int Count => items.Count;
        public int MaxCapacity => maxCapacity;
        public bool IsFull => items.Count >= maxCapacity;

        public void SetMaxCapacity(int capacity)
        {
            maxCapacity = Mathf.Max(1, capacity);
            NotifyChanged();
        }

        public int DirtyCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    if (!items[i].IsClean)
                        count++;
                }
                return count;
            }
        }

        public int CleanCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].IsClean)
                        count++;
                }
                return count;
            }
        }

        public event Action InventoryChanged;

        public bool TryAddItem(InventoryItem item)
        {
            if (item == null || IsFull)
                return false;

            items.Add(item);
            NotifyChanged();
            return true;
        }

        public bool TryTakeFirstDirtyItem(out InventoryItem item)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (!items[i].IsClean)
                {
                    item = items[i];
                    items.RemoveAt(i);
                    NotifyChanged();
                    return true;
                }
            }

            item = null;
            return false;
        }

        public bool TryTakeFirstCleanItem(out InventoryItem item)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].IsClean)
                {
                    item = items[i];
                    items.RemoveAt(i);
                    NotifyChanged();
                    return true;
                }
            }

            item = null;
            return false;
        }

        public bool RemoveItem(InventoryItem item)
        {
            if (item == null || !items.Remove(item))
                return false;

            NotifyChanged();
            return true;
        }

        public void Clear()
        {
            if (items.Count == 0)
                return;

            items.Clear();
            NotifyChanged();
        }

        private void NotifyChanged()
        {
            InventoryChanged?.Invoke();
            onInventoryChanged?.Invoke();
        }
    }
}

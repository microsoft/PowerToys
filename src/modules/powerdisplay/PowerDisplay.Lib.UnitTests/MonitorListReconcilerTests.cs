// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Services;

namespace PowerDisplay.UnitTests;

[TestClass]
public class MonitorListReconcilerTests
{
    [TestMethod]
    public void Reconcile_KeepsExistingItems()
    {
        var existing = new ObservableCollection<Item> { new("A", 1), new("B", 2) };
        var kept = existing[0];

        MonitorListReconciler.Reconcile(
            existing,
            new[] { new Item("A", 10), new Item("B", 20) },
            item => item.Id,
            item => item.Id,
            incoming => incoming,
            (current, incoming) => current.Value = incoming.Value);

        Assert.AreEqual(2, existing.Count);
        Assert.AreSame(kept, existing[0]);
        Assert.AreEqual(10, existing[0].Value);
        Assert.AreEqual(20, existing[1].Value);
    }

    [TestMethod]
    public void Reconcile_InsertsNewItemsInOrder()
    {
        var existing = new ObservableCollection<Item> { new("A", 1) };

        MonitorListReconciler.Reconcile(
            existing,
            new[] { new Item("A", 1), new Item("B", 2), new Item("C", 3) },
            item => item.Id,
            item => item.Id,
            incoming => incoming,
            (current, incoming) => current.Value = incoming.Value);

        var ids = existing.Select(i => i.Id).ToArray();
        var expectedIds = new[] { "A", "B", "C" };
        CollectionAssert.AreEqual(expectedIds, ids);
    }

    [TestMethod]
    public void Reconcile_UpdatesExistingItemsInPlace()
    {
        var existing = new ObservableCollection<Item> { new("A", 1) };
        var updated = 0;

        MonitorListReconciler.Reconcile(
            existing,
            new[] { new Item("A", 99) },
            item => item.Id,
            item => item.Id,
            incoming => incoming,
            (current, incoming) =>
            {
                current.Value = incoming.Value;
                updated++;
            });

        Assert.AreEqual(1, updated);
        Assert.AreEqual(99, existing[0].Value);
    }

    [TestMethod]
    public void Reconcile_RemovesOnlyDisconnectedItems()
    {
        var existing = new ObservableCollection<Item> { new("A", 1), new("B", 2), new("C", 3) };
        var removed = new List<string>();

        MonitorListReconciler.Reconcile(
            existing,
            new[] { new Item("A", 1), new Item("C", 3) },
            item => item.Id,
            item => item.Id,
            incoming => incoming,
            onRemove: item => removed.Add(item.Id));

        var ids = existing.Select(i => i.Id).ToArray();
        var expectedIds = new[] { "A", "C" };
        CollectionAssert.AreEqual(expectedIds, ids);
        var expectedRemoved = new[] { "B" };
        CollectionAssert.AreEqual(expectedRemoved, removed);
    }

    [TestMethod]
    public void Reconcile_ReordersSurvivorsToMatchIncoming()
    {
        var existing = new ObservableCollection<Item> { new("B", 2), new("A", 1) };
        var itemA = existing[1];
        var itemB = existing[0];

        MonitorListReconciler.Reconcile(
            existing,
            new[] { new Item("A", 10), new Item("B", 20) },
            item => item.Id,
            item => item.Id,
            incoming => incoming,
            (current, incoming) => current.Value = incoming.Value);

        Assert.AreSame(itemA, existing[0]);
        Assert.AreSame(itemB, existing[1]);
        Assert.AreEqual(10, existing[0].Value);
    }

    [TestMethod]
    public void Reconcile_ThrowsOnNullArguments()
    {
        Assert.ThrowsException<ArgumentNullException>(() =>
            MonitorListReconciler.Reconcile<Item, Item>(
                null!,
                Array.Empty<Item>(),
                item => item.Id,
                item => item.Id,
                incoming => incoming));
        Assert.ThrowsException<ArgumentNullException>(() =>
            MonitorListReconciler.Reconcile<Item, Item>(
                new List<Item>(),
                null!,
                item => item.Id,
                item => item.Id,
                incoming => incoming));
    }

    private sealed class Item
    {
        public Item(string id, int value)
        {
            Id = id;
            Value = value;
        }

        public string Id { get; }

        public int Value { get; set; }
    }
}

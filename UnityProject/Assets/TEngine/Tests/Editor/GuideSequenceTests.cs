using System;
using System.Collections.Generic;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class GuideSequenceTests
{
    private static GuideStep Step(string id) => new GuideStep { Id = id, Finish = GuideFinish.Middle };

    [Test]
    public void RuntimeMaskHasRendererBeforeFirstGraphicRaycast()
    {
        var root = new GameObject("GuideTest", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster))
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        try
        {
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var node = new GameObject("Mask", typeof(RectTransform));
            node.transform.SetParent(root.transform, false);
            var mask = node.AddComponent<GuideMask>();
            mask.Begin(Step("intro"));
            // 先检查组件本身，不能依赖 Graphic.canvasRenderer 的延迟初始化。
            Assert.IsTrue(node.TryGetComponent<CanvasRenderer>(out var renderer));
            var graphics = GraphicRegistry.GetRaycastableGraphicsForCanvas(root.GetComponent<Canvas>());
            Assert.IsTrue(graphics.Contains(mask));
            var pointer = new PointerEventData(null) { position = node.transform.position };
            var hits = new List<RaycastResult>();
            // 首帧尚未绘制时 depth 可以为 -1，但射线器仍会先读取 canvasRenderer.cull。
            Assert.DoesNotThrow(() => root.GetComponent<GraphicRaycaster>().Raycast(pointer, hits));
            Assert.AreSame(renderer, mask.canvasRenderer);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void MaskBlocksOutsideTargetAndDiscardsPressAcrossSteps()
    {
        var root = new GameObject("GuideTest", typeof(RectTransform), typeof(Canvas))
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        try
        {
            var target = new GameObject("Target", typeof(RectTransform)).GetComponent<RectTransform>();
            target.SetParent(root.transform, false);
            target.sizeDelta = new Vector2(60, 60);
            var mask = new GameObject("Mask", typeof(RectTransform)).AddComponent<GuideMask>();
            mask.transform.SetParent(root.transform, false);
            var center = RectTransformUtility.WorldToScreenPoint(null, target.position);
            var outside = center + Vector2.right * 35;
            mask.SetHole(new Rect(-40, -40, 80, 80), 2);
            mask.Begin(new GuideStep { Target = target, Finish = GuideFinish.Manual });
            Assert.IsFalse(mask.Raycast(center, null));
            Assert.IsTrue(mask.Raycast(outside, null), "高亮的 padding 不应放行底层点击");

            var click = new PointerEventData(null) { position = center };
            int count = 0;
            mask.Clicked = () => count++;
            mask.Begin(new GuideStep { Target = target, Finish = GuideFinish.Strong });
            Assert.IsTrue(mask.Raycast(center, null));
            mask.OnPointerDown(click);
            mask.OnPointerClick(click);
            Assert.AreEqual(1, count);
            mask.OnPointerDown(click);
            mask.Begin(Step("next"));
            mask.OnPointerClick(click);
            Assert.AreEqual(1, count);
            mask.OnPointerDown(click);
            mask.OnPointerClick(click);
            Assert.AreEqual(2, count);
            mask.Begin(new GuideStep { Finish = GuideFinish.Weak });
            Assert.IsFalse(mask.raycastTarget);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void EllipseRejectsRectangleCornersAndEmptyHoles()
    {
        var hole = new Rect(20, -50, 200, 80);
        var corner = new Vector2(25, -45);
        Assert.IsTrue(GuideMask.Contains(hole, GuideShape.Rectangle, corner));
        Assert.IsFalse(GuideMask.Contains(hole, GuideShape.Ellipse, corner));
        Assert.IsTrue(GuideMask.Contains(hole, GuideShape.Ellipse, new Vector2(210, -10)));
        Assert.IsFalse(GuideMask.Contains(default, GuideShape.Circle, Vector2.zero));
    }

    [Test]
    public void StartsAtIdAndRejectsStaleCompletion()
    {
        var sequence = new GuideSequence(new[] { Step("a"), Step("b"), Step("c") }, "b");
        Assert.IsFalse(sequence.Advance("a"));
        Assert.AreEqual("b", sequence.Current.Id);
        Assert.IsFalse(sequence.Tick(100));
        Assert.IsTrue(sequence.Advance("b"));
        Assert.IsFalse(sequence.Advance("b"));
        Assert.IsTrue(sequence.Advance("c"));
        Assert.IsNull(sequence.Current);
        Assert.IsFalse(sequence.Advance("c"));
    }

    [Test]
    public void WeakStepClockResetsOnSkipAndReplay()
    {
        var steps = new[]
        {
            new GuideStep { Id = "a", Finish = GuideFinish.Weak, Duration = 1 },
            new GuideStep { Id = "b", Finish = GuideFinish.Weak, Duration = 1 }
        };
        var sequence = new GuideSequence(steps);
        Assert.IsFalse(sequence.Tick(0.75f));
        Assert.IsTrue(sequence.Advance("a"));
        Assert.IsFalse(sequence.Tick(0.25f));
        Assert.IsTrue(sequence.Tick(0.75f));
        Assert.IsFalse(new GuideSequence(steps).Tick(0.5f));
    }

    [Test]
    public void RejectsEmptyDuplicateAndMissingIds()
    {
        Assert.Throws<ArgumentException>(() => new GuideSequence(Array.Empty<GuideStep>()));
        Assert.Throws<ArgumentException>(() => new GuideSequence(new[] { Step(" ") }));
        Assert.Throws<ArgumentException>(() => new GuideSequence(new[] { Step("a"), Step("a") }));
        Assert.Throws<ArgumentException>(() => new GuideSequence(new[] { Step("a") }, "missing"));
    }

    [Test]
    public void RejectsInvalidTimersAndOutOfOrderCues()
    {
        var step = new GuideStep { Id = "a", Finish = GuideFinish.Weak, Duration = float.NaN };
        Assert.Throws<ArgumentException>(() => new GuideSequence(new[] { step }));
        step.Duration = 1;
        step.Gamepad = new[] { new GuideKeyCue { Time = 2 }, new GuideKeyCue { Time = 1 } };
        Assert.Throws<ArgumentException>(() => new GuideSequence(new[] { step }));
    }
}

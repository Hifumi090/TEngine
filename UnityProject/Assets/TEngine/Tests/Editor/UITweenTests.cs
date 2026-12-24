using System.Collections;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using GameLogic;
using NUnit.Framework;
using TEngine;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using FrameworkTween = TEngine.Utility.Tween;

public sealed class UITweenTests
{
    private const string SceneKey = "TEngine.UITweenTests.Scene";

    private sealed class AnimatedWidget : UIWidget
    {
        public UniTask Play(Tween tween) => PlayTweenAsync(tween);
        public UniTask Play(long tweenId) => PlayTweenAsync(tweenId);
    }

    private sealed class AnimatedWindow : UIWindow
    {
        public UniTask Play(Tween tween) => PlayTweenAsync(tween);
    }

    private static void VerifyWindowLifetime()
    {
        // 跳过资源加载，使用真实 Canvas 验证隐藏不依赖 SetActive。
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var panel = new GameObject("Window", typeof(RectTransform), typeof(Canvas));
        var window = new AnimatedWindow();
        typeof(UIWindow).GetMethod("Handle_Completed", flags).Invoke(window, new object[] { panel });
        window.Visible = true;
        var pending = window.Play(panel.transform.DOScale(2, 30));
        window.Visible = false;
        Assert.IsTrue(panel.activeSelf);
        Assert.IsTrue(pending.SuppressCancellationThrow().GetAwaiter().GetResult());
        window.Visible = true;
        var closing = window.Play(panel.transform.DOScale(3, 30));
        typeof(UIWindow).GetMethod("InternalDestroy", flags).Invoke(window, new object[] { true });
        Assert.IsTrue(closing.SuppressCancellationThrow().GetAwaiter().GetResult());
    }

    private static void VerifyFrameworkHelper()
    {
        var rect = new GameObject("Helper", typeof(RectTransform)).GetComponent<RectTransform>();
        var independent = rect.DOScale(3f, 30f);
        var move = FrameworkTween.UIAnchoredPosition(rect, Vector2.one, Vector2.one * 10f, 1f, endDelay: 0.5f);
        Assert.IsTrue(FrameworkTween.IsAlive(move));
        int completed = 0;
        FrameworkTween.OnComplete(move, () => completed++);
        FrameworkTween.Complete(move);
        Assert.AreEqual(1, completed);
        Assert.AreEqual(Vector2.one * 10f, rect.anchoredPosition);
        Assert.IsFalse(FrameworkTween.IsAlive(move));
        var delay = FrameworkTween.Delay(rect, 30f, () => completed++);
        var other = FrameworkTween.Delay(30f, () => completed++);
        Assert.AreEqual(1, FrameworkTween.GetTweenCount(rect));
        Assert.AreEqual(1, FrameworkTween.StopAll(rect));
        Assert.IsFalse(FrameworkTween.IsAlive(delay));
        Assert.IsTrue(FrameworkTween.IsAlive(other));
        Assert.AreEqual(1, FrameworkTween.CompleteAll());
        Assert.AreEqual(2, completed);
        var values = new long[1];
        var custom = FrameworkTween.Custom(values, 0L, 123L, 1f, (long[] data, long value) => data[0] = value);
        FrameworkTween.Complete(custom);
        Assert.AreEqual(123L, values[0]);
        Assert.IsTrue(independent.IsActive());
        independent.Kill();
        Object.Destroy(rect.gameObject);
    }

    [UnityTest]
    public IEnumerator TweenIdsSupportCompletionStopAndCancellation()
    {
        SpriteTestSceneState.Capture(SceneKey);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        try
        {
            yield return new EnterPlayMode();
            VerifyAsyncHelper();
            yield return new ExitPlayMode();
        }
        finally
        {
            if (!EditorApplication.isPlaying) SpriteTestSceneState.Restore(SceneKey);
        }
    }

    private static void VerifyAsyncHelper()
    {
        var widget = new UIBase().CreateWidget<AnimatedWidget>(new GameObject("Async", typeof(RectTransform)));
        var target = widget.rectTransform;
        int callbacks = 0;
        var move = FrameworkTween.UIAnchoredPosition(target, Vector2.one, 30f);
        var first = move.ToUniTask();
        var second = FrameworkTween.ToUniTask(move);
        Assert.AreEqual(UniTaskStatus.Pending, first.Status);
        FrameworkTween.OnComplete(move, () => callbacks++);
        FrameworkTween.Complete(move);
        first.GetAwaiter().GetResult();
        second.GetAwaiter().GetResult();
        Assert.AreEqual(1, callbacks);
        Assert.IsFalse(FrameworkTween.IsAlive(move));
        Assert.AreEqual(UniTaskStatus.Succeeded, move.ToUniTask().Status);

        var delay = FrameworkTween.Delay(target, 30f, () => callbacks++);
        var stopped = delay.ToUniTask();
        FrameworkTween.Stop(delay);
        Assert.IsTrue(stopped.SuppressCancellationThrow().GetAwaiter().GetResult());

        using var source = new CancellationTokenSource();
        var fade = FrameworkTween.Alpha(widget.gameObject.AddComponent<CanvasGroup>(), 0f, 30f);
        var waiting = fade.ToUniTask(source.Token);
        var independent = target.DOScale(2f, 30f);
        var raw = independent.ToUniTask();
        source.Cancel();
        Assert.IsTrue(waiting.SuppressCancellationThrow().GetAwaiter().GetResult());
        Assert.IsFalse(FrameworkTween.IsAlive(fade));
        Assert.IsTrue(independent.IsActive());
        independent.Complete();
        raw.GetAwaiter().GetResult();

        var preCanceled = FrameworkTween.Delay(target, 30f, () => callbacks++);
        Assert.IsTrue(preCanceled.ToUniTask(source.Token).SuppressCancellationThrow().GetAwaiter().GetResult());
        Assert.IsFalse(FrameworkTween.IsAlive(preCanceled));
        var hidden = widget.Play(FrameworkTween.Delay(target, 30f, () => callbacks++));
        widget.Visible = false;
        Assert.IsTrue(hidden.SuppressCancellationThrow().GetAwaiter().GetResult());
        Assert.AreEqual(0, FrameworkTween.GetTweenCount(target));
        Assert.AreEqual(1, callbacks);
        widget.Destroy();
    }

    [UnityTest]
    public IEnumerator HideCancelsOwnedTweensAndReuseGetsNewLifetime()
    {
        SpriteTestSceneState.Capture(SceneKey);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        try
        {
            yield return new EnterPlayMode();
            VerifyFrameworkHelper();
            VerifyWindowLifetime();
            var parent = new UIBase().CreateWidget<AnimatedWidget>(new GameObject("Parent", typeof(RectTransform)));
            var child = parent.CreateWidget<AnimatedWidget>(new GameObject("Child", typeof(RectTransform)));
            var move = child.rectTransform.DOAnchorPos(Vector2.one, 30);
            var pending = child.Play(move);
            var independent = child.transform.DOScale(2, 30);
            parent.Visible = false;
            Assert.IsFalse(move.IsActive());
            Assert.IsTrue(pending.SuppressCancellationThrow().GetAwaiter().GetResult());
            Assert.IsTrue(independent.IsActive());
            independent.Kill();

            parent.Visible = true;
            var fade = child.gameObject.AddComponent<CanvasGroup>().DOFade(0, 30);
            var complete = child.Play(fade);
            fade.Complete();
            complete.GetAwaiter().GetResult();

            var text = child.gameObject.AddComponent<TextMeshProUGUI>();
            var typing = text.DOText("TEngine", 30);
            var closing = child.Play(typing);
            parent.Destroy();
            Assert.IsFalse(typing.IsActive());
            Assert.IsTrue(closing.SuppressCancellationThrow().GetAwaiter().GetResult());
            yield return new ExitPlayMode();
        }
        finally
        {
            if (!EditorApplication.isPlaying) SpriteTestSceneState.Restore(SceneKey);
        }
    }
}

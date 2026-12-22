using System.Collections;
using System.Reflection;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using GameLogic;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class UITweenTests
{
    private const string SceneKey = "TEngine.UITweenTests.Scene";

    private sealed class AnimatedWidget : UIWidget
    {
        public UniTask Play(Tween tween) => PlayTweenAsync(tween);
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

    [UnityTest]
    public IEnumerator HideCancelsOwnedTweensAndReuseGetsNewLifetime()
    {
        SpriteTestSceneState.Capture(SceneKey);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        try
        {
            yield return new EnterPlayMode();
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

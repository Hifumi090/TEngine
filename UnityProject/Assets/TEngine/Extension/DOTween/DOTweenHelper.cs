using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace TEngine
{
    /// <summary>只管理经 Utility.Tween 创建的动画，不占用业务的 DOTween ID 或全局控制接口。</summary>
    internal sealed class DOTweenHelper : Utility.Tween.IAsyncTweenHelper
    {
        private readonly Dictionary<long, Tween> _active = new();
        private static long _nextId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            Utility.Tween.SetTweenHelper(new DOTweenHelper());
        }

        private long Track(Tween tween, object target, bool unscaled)
        {
            var id = ++_nextId;
            tween.SetTarget(target).SetUpdate(unscaled).SetAutoKill(true).SetRecyclable(false);
            if (target is Component component && component != null) tween.SetLink(component.gameObject);
            else if (target is GameObject go && go != null) tween.SetLink(go);
            _active.Add(id, tween);
            tween.onKill += () => _active.Remove(id);
            return id;
        }

        private long Play(Tween tween, Ease ease, int cycles, CycleMode mode, float startDelay, float endDelay, bool unscaled)
        {
            if (tween == null) throw new GameFrameworkException("DOTween could not create the requested tween.");
            if (ease < Ease.Default || ease > Ease.InOutBounce || cycles == 0 || cycles < -1 ||
                mode < CycleMode.Restart || mode > CycleMode.Rewind)
            {
                tween.Kill();
                throw new ArgumentException("Invalid tween ease, cycle count or cycle mode.");
            }

            // 两套枚举从 Linear 到 InOutBounce 的值一致。Default 使用 DOTween 配置。
            if (ease != Ease.Default) tween.SetEase((DG.Tweening.Ease)ease);
            var loop = mode switch
            {
                CycleMode.Incremental => LoopType.Incremental,
                CycleMode.Yoyo or CycleMode.Rewind => LoopType.Yoyo,
                _ => LoopType.Restart
            };
            var target = tween.target;
            tween.SetLoops(cycles, loop);
            if (endDelay > 0 && cycles != -1)
            {
                tween = DOTween.Sequence().Append(tween).AppendInterval(endDelay);
            }
            if (startDelay > 0) tween.SetDelay(startDelay, false);
            return Track(tween, target, unscaled);
        }

        public bool IsAlive(long tweenId) => _active.TryGetValue(tweenId, out var tween) && tween.IsActive();

        public UniTask ToUniTask(long tweenId, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                Stop(tweenId);
                return UniTask.FromCanceled(cancellationToken);
            }
            if (!_active.TryGetValue(tweenId, out var tween) || !tween.IsActive()) return UniTask.CompletedTask;
            if (tween.IsComplete()) return UniTask.CompletedTask;
            return WaitForTween(tween, cancellationToken);
        }

        private static async UniTask WaitForTween(Tween tween, CancellationToken token)
        {
            // 原生 ToUniTask 会接管 onKill；这里追加监听，保留 ID 清理回调和其他等待者。
            var completion = new UniTaskCompletionSource();
            bool completed = false;
            tween.onComplete += () => completed = true;
            tween.onKill += () =>
            {
                if (completed) completion.TrySetResult();
                else completion.TrySetCanceled(token);
            };
            using var registration = token.RegisterWithoutCaptureExecutionContext(Cancel, tween);
            await completion.Task;
        }

        private static void Cancel(object state)
        {
            var tween = (Tween)state;
            if (PlayerLoopHelper.IsMainThread) tween.Kill();
            else PlayerLoopHelper.AddContinuation(PlayerLoopTiming.Update, () => tween.Kill());
        }

        public bool IsTweening(object onTarget) => GetTweenCount(onTarget) != 0;

        public int GetTweenCount(object onTarget)
        {
            int count = 0;
            foreach (var tween in _active.Values)
            {
                if (tween.IsActive() && (onTarget == null || ReferenceEquals(tween.target, onTarget))) count++;
            }
            return count;
        }

        public void Stop(long tweenId)
        {
            if (_active.TryGetValue(tweenId, out var tween)) tween.Kill();
        }

        public void Complete(long tweenId)
        {
            if (_active.TryGetValue(tweenId, out var tween)) tween.Complete();
        }

        public int StopAll(object onTarget) => FinishAll(onTarget, false);
        public int CompleteAll(object onTarget) => FinishAll(onTarget, true);

        private int FinishAll(object target, bool complete)
        {
            // 回调可以创建或停止其他动画；本次只处理调用时的快照。
            int count = 0;
            foreach (var tween in new List<Tween>(_active.Values))
            {
                if (!tween.IsActive() || (target != null && !ReferenceEquals(tween.target, target))) continue;
                if (complete)
                {
                    if (tween.Loops() == -1) continue;
                    tween.Complete();
                }
                else tween.Kill();
                count++;
            }
            return count;
        }

        public void OnComplete(long tweenId, Action callback)
        {
            if (callback != null && _active.TryGetValue(tweenId, out var tween)) tween.onComplete += callback.Invoke;
        }

        public long Delay(float duration, Action callback, bool unscaled, bool warn)
            => Delay(null, duration, callback, unscaled, warn);

        public long Delay(object target, float duration, Action callback, bool unscaled, bool warn)
        {
            var tween = DOTween.Sequence().AppendInterval(duration);
            tween.OnComplete(() =>
            {
                if (target is UnityEngine.Object obj && obj == null) return;
                callback?.Invoke();
            });
            if (warn && target is UnityEngine.Object owner)
            {
                tween.OnKill(() =>
                {
                    if (owner == null) Debug.LogWarning("Utility.Tween.Delay target was destroyed.");
                });
            }
            return Track(tween, target, unscaled);
        }

        public long Position(Transform target, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOMove(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long Position(Transform target, Vector3 start, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOMove(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long PositionX(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOMoveX(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long PositionX(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOMoveX(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long PositionY(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOMoveY(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long PositionY(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOMoveY(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long PositionZ(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOMoveZ(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long PositionZ(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOMoveZ(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);

        public long LocalPosition(Transform target, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalMove(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long LocalPosition(Transform target, Vector3 start, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalMove(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long LocalPositionX(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalMoveX(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long LocalPositionX(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalMoveX(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long LocalPositionY(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalMoveY(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long LocalPositionY(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalMoveY(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long LocalPositionZ(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalMoveZ(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long LocalPositionZ(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalMoveZ(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);

        public long Rotation(Transform target, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DORotate(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long Rotation(Transform target, Vector3 start, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DORotate(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long LocalRotation(Transform target, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalRotate(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long LocalRotation(Transform target, Vector3 start, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalRotate(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long Rotation(Transform target, Quaternion end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DORotateQuaternion(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long Rotation(Transform target, Quaternion start, Quaternion end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DORotateQuaternion(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long LocalRotation(Transform target, Quaternion end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalRotateQuaternion(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long LocalRotation(Transform target, Quaternion start, Quaternion end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOLocalRotateQuaternion(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);

        public long Scale(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Scale(target, Vector3.one * end, duration, ease, cycles, mode, delay, tail, unscaled);
        public long Scale(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Scale(target, Vector3.one * start, Vector3.one * end, duration, ease, cycles, mode, delay, tail, unscaled);
        public long Scale(Transform target, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOScale(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long Scale(Transform target, Vector3 start, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOScale(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long ScaleX(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOScaleX(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long ScaleX(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOScaleX(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long ScaleY(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOScaleY(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long ScaleY(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOScaleY(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long ScaleZ(Transform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOScaleZ(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long ScaleZ(Transform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOScaleZ(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);

        public long Color(SpriteRenderer target, Color end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOColor(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long Color(SpriteRenderer target, Color start, Color end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOColor(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long MaterialColor(Material target, Color start, Color end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOColor(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long Alpha(SpriteRenderer target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOFade(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long Alpha(SpriteRenderer target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOFade(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);

        public long Color(Graphic target, Color end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOColor(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long Color(Graphic target, Color start, Color end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOColor(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long Alpha(Graphic target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOFade(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long Alpha(Graphic target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOFade(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long Alpha(CanvasGroup target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOFade(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long Alpha(CanvasGroup target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOFade(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long UIFillAmount(Image target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOFillAmount(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UIFillAmount(Image target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOFillAmount(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long UISliderValue(Slider target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOValue(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UISliderValue(Slider target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOValue(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);

        public long UINormalizedPosition(ScrollRect target, Vector2 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DONormalizedPos(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UINormalizedPosition(ScrollRect target, Vector2 start, Vector2 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
        {
            target.normalizedPosition = start;
            return UINormalizedPosition(target, end, duration, ease, cycles, mode, delay, tail, unscaled);
        }
        public long UIHorizontalNormalizedPosition(ScrollRect target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOHorizontalNormalizedPos(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UIHorizontalNormalizedPosition(ScrollRect target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
        {
            target.horizontalNormalizedPosition = start;
            return UIHorizontalNormalizedPosition(target, end, duration, ease, cycles, mode, delay, tail, unscaled);
        }
        public long UIVerticalNormalizedPosition(ScrollRect target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOVerticalNormalizedPos(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UIVerticalNormalizedPosition(ScrollRect target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
        {
            target.verticalNormalizedPosition = start;
            return UIVerticalNormalizedPosition(target, end, duration, ease, cycles, mode, delay, tail, unscaled);
        }

        public long UIAnchoredPosition(RectTransform target, Vector2 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOAnchorPos(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UIAnchoredPosition(RectTransform target, Vector2 start, Vector2 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOAnchorPos(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long UIAnchoredPositionX(RectTransform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOAnchorPosX(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UIAnchoredPositionX(RectTransform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOAnchorPosX(end, duration).From(new Vector2(start, target.anchoredPosition.y)), ease, cycles, mode, delay, tail, unscaled);
        public long UIAnchoredPositionY(RectTransform target, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOAnchorPosY(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UIAnchoredPositionY(RectTransform target, float start, float end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOAnchorPosY(end, duration).From(new Vector2(target.anchoredPosition.x, start)), ease, cycles, mode, delay, tail, unscaled);
        public long UIAnchoredPosition3D(RectTransform target, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOAnchorPos3D(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UIAnchoredPosition3D(RectTransform target, Vector3 start, Vector3 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOAnchorPos3D(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);
        public long UISizeDelta(RectTransform target, Vector2 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOSizeDelta(end, duration), ease, cycles, mode, delay, tail, unscaled);
        public long UISizeDelta(RectTransform target, Vector2 start, Vector2 end, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
            => Play(target.DOSizeDelta(end, duration).From(start), ease, cycles, mode, delay, tail, unscaled);

        public long Custom<T>(T target, Vector3 start, Vector3 end, float duration, Action<T, Vector3> change,
            Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled) where T : class
            => Play(DOTween.To(() => start, value => change(target, value), end, duration).SetTarget(target),
                ease, cycles, mode, delay, tail, unscaled);

        public long Custom<T>(T target, long start, long end, float duration, Action<T, long> change,
            Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled) where T : class
            => Play(DOTween.To(() => start, (long value) => change(target, value), end, duration).SetTarget(target),
                ease, cycles, mode, delay, tail, unscaled);

        public long Custom<T>(T target, float start, float end, float duration, Action<T, float> change,
            Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled) where T : class
            => Play(DOTween.To(() => start, (float value) => change(target, value), end, duration).SetTarget(target),
                ease, cycles, mode, delay, tail, unscaled);

        public long MoveBezierPath(Transform target, Vector3[] path, float duration, Ease ease, int cycles, CycleMode mode, float delay, float tail, bool unscaled)
        {
            if (path == null || path.Length == 0 || path.Length % 3 != 0)
                throw new ArgumentException("Expected one or more groups of endpoint, control point 1, control point 2.", nameof(path));
            return Play(target.DOPath(path, duration, PathType.CubicBezier), ease, cycles, mode, delay, tail, unscaled);
        }
    }
}

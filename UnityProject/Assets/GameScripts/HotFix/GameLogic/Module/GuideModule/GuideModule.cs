using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameLogic
{
    public sealed class GuideModule
    {
        internal GuideModule() { }

        private GuideSequence _sequence;
        private GuideWindow _window;
        private Action _completed;
        public string CurrentId => _sequence?.Current?.Id;
        public bool IsPlaying => _sequence != null;

        public void PlayLists(IEnumerable<GuideList> lists, string startId = null, Action completed = null)
        {
            var steps = new List<GuideStep>();
            foreach (var list in lists)
            {
                if (list != null && list.Steps != null)
                    steps.AddRange(list.Steps);
            }
            Play(steps, startId, completed);
        }

        public void Play(IEnumerable<GuideStep> steps, string startId = null, Action completed = null)
        {
            var sequence = new GuideSequence(steps, startId);
            var ui = GameModule.UI;
            if (UIModule.UIRoot == null)
                throw new InvalidOperationException("请在 UI 模块初始化后播放引导。");

            Stop();
            _sequence = sequence;
            _completed = completed;
            ui.ShowUI<GuideWindow>(this);
            // 纯代码面板同步创建。UniTaskVoid 加载链的异常不会直接抛给调用方。
            if (_window == null)
            {
                Stop();
                throw new InvalidOperationException("引导窗口初始化失败。");
            }
        }

        internal void Attach(GuideWindow window)
        {
            window.ShowStep(_sequence.Current);
            _window = window;
        }

        internal void Detached(GuideWindow window)
        {
            if (_window == window)
                Clear();
        }

        internal void Update(float delta)
        {
            if (!_window.HasTarget)
                Stop();
            else if (_sequence.Tick(delta))
                Finish(CurrentId);
            else
                _window.Render(_sequence.Elapsed);
        }

        internal void Click()
        {
            var sequence = _sequence;
            var step = sequence.Current;
            step.OnClick?.Invoke();
            // 点击回调可能关闭窗口、主动推进或重新播放同一 ID。
            if (_sequence == sequence && sequence.Current == step)
                Finish(step.Id);
        }

        public bool Finish(string id)
        {
            if (_sequence == null || !_sequence.Advance(id))
                return false;

            if (_sequence.Current != null)
            {
                _window.ShowStep(_sequence.Current);
            }
            else
            {
                var completed = _completed;
                Stop();
                completed?.Invoke();
            }
            return true;
        }

        public void Stop()
        {
            if (!IsPlaying)
                return;
            Clear();
            GameModule.UI.CloseUI<GuideWindow>();
        }

        private void Clear()
        {
            _window = null;
            _sequence = null;
            _completed = null;
        }
    }
}

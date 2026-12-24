using System;
using System.Collections.Generic;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TEngine.Resource.Tests")]
#endif

namespace GameLogic
{
    public enum GuideFinish
    {
        Strong, // 仅点击高亮目标
        Middle, // 点击任意位置
        Weak,   // 不拦截，自动结束
        Manual  // 目标可交互，由业务确认完成
    }

    // 每次播放独享游标和时钟，取消时不留下计时器或异步回调。
    internal sealed class GuideSequence
    {
        private readonly List<GuideStep> _steps;
        private int _index;
        public float Elapsed { get; private set; }
        public GuideStep Current => _index < _steps.Count ? _steps[_index] : null;

        public GuideSequence(IEnumerable<GuideStep> steps, string startId = null)
        {
            _steps = new List<GuideStep>(steps);
            var ids = new HashSet<string>();
            foreach (var step in _steps)
            {
                if (step == null || string.IsNullOrWhiteSpace(step.Id) || !ids.Add(step.Id))
                    throw new ArgumentException("引导步骤 ID 不能为空或重复。", nameof(steps));
                if (step.Finish == GuideFinish.Weak && (!(step.Duration > 0) || float.IsInfinity(step.Duration)))
                    throw new ArgumentException($"弱引导 {step.Id} 需要有效的正数时长。", nameof(steps));
                if ((step.Finish == GuideFinish.Strong || step.Finish == GuideFinish.Manual) && step.Target == null)
                    throw new ArgumentException($"引导 {step.Id} 缺少目标。", nameof(steps));
                float lastTime = 0;
                if (step.Gamepad == null)
                    continue;
                foreach (var cue in step.Gamepad)
                {
                    if (!(cue.Time >= lastTime) || float.IsInfinity(cue.Time))
                        throw new ArgumentException($"引导 {step.Id} 的手柄提示须按非负时间升序配置。", nameof(steps));
                    lastTime = cue.Time;
                }
            }

            _index = string.IsNullOrEmpty(startId) ? 0 : _steps.FindIndex(s => s.Id == startId);
            if (_index < 0 || _index >= _steps.Count)
                throw new ArgumentException($"没有可播放的引导步骤：{startId}", nameof(startId));
        }

        public bool Tick(float seconds)
        {
            Elapsed += seconds;
            return Current?.Finish == GuideFinish.Weak && Elapsed >= Current.Duration;
        }

        public bool Advance(string id)
        {
            if (Current == null || Current.Id != id)
                return false;
            _index++;
            Elapsed = 0;
            return true;
        }
    }
}

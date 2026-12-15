using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SolarVoyage.Core
{
    /// <summary>
    /// 오래 걸리는 계산. 실행 파일에서는 다른 스레드에서 돌고, 스레드가 없는 웹에서는 잘게 나눈 단계를 매 프레임 조금씩 한다 (Pump).
    /// 계산은 단계마다 yield 하는 함수로 쓴다 (값은 쓰지 않는다).
    /// </summary>
    public sealed class Background
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        public static bool Threaded = false;
#else
        public static bool Threaded = true;
#endif
        private static readonly List<Background> Waiting = new();

        private readonly IEnumerator<int> _steps;
        private readonly CancellationToken _cancel;
        private readonly Task _task;
        private bool _done;

        public bool Done => _task != null ? _task.IsCompleted : _done;
        public bool Canceled { get; private set; }
        public Exception Error { get; private set; }

        private Background(IEnumerable<int> steps, CancellationToken cancel)
        {
            _steps = steps.GetEnumerator();
            _cancel = cancel;
            if (Threaded)
                _task = Task.Run(Finish);
            else
                Waiting.Add(this);
        }

        public static Background Run(IEnumerable<int> steps, CancellationToken cancel = default) => new(steps, cancel);

        /// <summary>끝날 때까지 여기서 한다 (다른 스레드에서 하던 것이면 기다린다).</summary>
        public void Wait()
        {
            if (_task != null)
                _task.Wait();
            else
                Finish();
        }

        private void Finish()
        {
            while (!_done)
                Step();
        }

        private void Step()
        {
            try
            {
                if (_cancel.IsCancellationRequested)
                    Canceled = _done = true;
                else if (!_steps.MoveNext())
                    _done = true;
            }
            catch (OperationCanceledException)
            {
                Canceled = _done = true;
            }
            catch (Exception e)
            {
                Error = e;
                _done = true;
            }
        }

        /// <summary>매 프레임: 밀린 계산을 이 시간만큼만 한다. 나중에 시킨 것(화면에서 기다리는 것)부터.</summary>
        public static void Pump(double milliseconds)
        {
            if (Waiting.Count == 0)
                return;
            var clock = Stopwatch.StartNew();
            while (Waiting.Count > 0 && clock.Elapsed.TotalMilliseconds < milliseconds)
            {
                var last = Waiting[^1];
                if (!last._done)
                    last.Step();
                if (last._done)
                    Waiting.Remove(last);
            }
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using UnityEngine;

namespace DefaultNamespace
{
    /// <summary>
    /// 主线程派发器（全局单例）
    /// - 在 Unity 主线程 Update() 中消费队列
    /// - 支持 Action / Func<T> / Func<Task> / Func<Task<T>>
    /// </summary>
    public sealed class MainThreadDispatcher : MonoBehaviour
    {
        private static MainThreadDispatcher _instance;
        private static readonly object _lock = new();

        private readonly ConcurrentQueue<Action> _queue = new();

        public static MainThreadDispatcher Instance
        {
            get
            {
                if (_instance != null) return _instance;

                lock (_lock)
                {
                    if (_instance != null) return _instance;

                    // 尝试在场景中找（若你手动放了一个）
                    _instance = FindObjectOfType<MainThreadDispatcher>();
                    if (_instance != null) return _instance;

                    // 自动创建
                    var go = new GameObject(nameof(MainThreadDispatcher));
                    _instance = go.AddComponent<MainThreadDispatcher>();
                    DontDestroyOnLoad(go);
                    return _instance;
                }
            }
        }

        private void Awake()
        {
            if (_instance == null)
            {
                _instance = this;
                DontDestroyOnLoad(gameObject);
                return;
            }

            if (_instance != this)
            {
                Destroy(gameObject);
            }
        }

        private void Update()
        {
            while (_queue.TryDequeue(out var a))
            {
                a?.Invoke();
            }
        }

        private void Enqueue(Action action)
        {
            if (action == null) return;
            _queue.Enqueue(action);
        }

        // ========== 对外 API：尽量做到“只传一个函数” ==========

        /// <summary>无返回、同步 job（在主线程执行）</summary>
        public static Task Run(Action job)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Instance.Enqueue(() =>
            {
                job?.Invoke(); tcs.TrySetResult(true); 
            });
            return tcs.Task;
        }

        /// <summary>有返回、同步 job（在主线程执行）</summary>
        public static Task<T> Run<T>(Func<T> job)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Instance.Enqueue(() =>
            {
                tcs.TrySetResult(job != null ? job() : default); 
            });
            return tcs.Task;
        }

        /// <summary>无返回、异步 job（在主线程启动并 await）</summary>
        public static Task RunAsync(Func<Task> job)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Instance.Enqueue(async () =>
            {
                if (job != null) await job();
                tcs.TrySetResult(true);
            });
            return tcs.Task;
        }

        /// <summary>有返回、异步 job（在主线程启动并 await）</summary>
        public static Task<T> RunAsync<T>(Func<Task<T>> job)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Instance.Enqueue(async () =>
            {
                if (job == null) { tcs.TrySetResult(default); return; }
                var result = await job();
                tcs.TrySetResult(result);
            });
            return tcs.Task;
        }
    }
}

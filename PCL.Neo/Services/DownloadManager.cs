using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PCL.Neo.Services;

/// <summary>后台下载的状态。</summary>
public enum BgDownloadState
{
    Queued,
    Active,
    Completed,
    Failed,
    Cancelled
}

/// <summary>
/// 一条后台下载任务。进度 / 状态文本由调用方（下载页的进度回调）回写，
/// State 由 DownloadManager 的调度队列维护；从后台线程回写绑定属性时需自行切回 UI 线程。
/// </summary>
public sealed partial class BackgroundDownload : ObservableObject
{
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;

    public string Id { get; } = Guid.NewGuid().ToString("N");

    public string Name { get; init; } = "";

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _statusText = "等待中…";

    private BgDownloadState _state = BgDownloadState.Queued;

    public BgDownloadState State
    {
        get => _state;
        set
        {
            if (_state == value) return;
            _state = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StateText));
            OnPropertyChanged(nameof(CanCancel));
            OnPropertyChanged(nameof(CanRemove));
        }
    }

    /// <summary>状态的中文文案（供界面徽标显示）。</summary>
    public string StateText => State switch
    {
        BgDownloadState.Queued => "排队中",
        BgDownloadState.Active => "下载中",
        BgDownloadState.Completed => "已完成",
        BgDownloadState.Failed => "失败",
        BgDownloadState.Cancelled => "已取消",
        _ => ""
    };

    public bool CanCancel => State is BgDownloadState.Queued or BgDownloadState.Active;

    public bool CanRemove => State is BgDownloadState.Completed or BgDownloadState.Failed or BgDownloadState.Cancelled;

    internal void AttachCts(CancellationTokenSource cts)
    {
        lock (_lock) _cts = cts;
    }

    internal void DetachCts()
    {
        lock (_lock) _cts = null;
    }

    /// <summary>请求取消。排队中（还没拿到 CTS）的任务直接标记为已取消，调度器会跳过它。</summary>
    public void Cancel()
    {
        CancellationTokenSource? cts;
        lock (_lock) cts = _cts;
        if (cts is not null)
        {
            // RunAsync 结束时会先 DetachCts 再释放 CTS，这里可能与之并发。
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { /* 任务已结束，无需取消 */ }
            return;
        }

        if (State == BgDownloadState.Queued) State = BgDownloadState.Cancelled;
    }
}

/// <summary>
/// 后台下载队列（单例）。下载页的各类下载（原版 / 加载器 / 资源）都委托到这里异步执行，
/// 页面不再被阻塞，可在「下载管理」面板里查看进度、取消或移除。
/// 任务工作在单例里，离开下载页也不会被中断。
///
/// A 批次补完：
///  * 「下载设置 → 同时下载数」真实作用于这里的调度队列（不再是一次性全部开跑）；
///  * 队列增减 / 任务状态变化通过 Changed 事件广播，供「后台设置 / 下载设置」实时刷新状态文本。
/// </summary>
public sealed class DownloadManager
{
    private sealed record PendingJob(BackgroundDownload Item,
        Func<BackgroundDownload, CancellationToken, Task> Work);

    private readonly LauncherSettings _settings;
    private readonly object _sync = new();
    private Queue<PendingJob> _pending = new();
    private int _running;

    public ObservableCollection<BackgroundDownload> Items { get; } = new();

    /// <summary>队列内容或任一任务状态发生变化时触发（订阅方需自行切回 UI 线程）。</summary>
    public event Action? Changed;

    public int ActiveCount =>
        Items.Count(i => i.State is BgDownloadState.Queued or BgDownloadState.Active);

    /// <summary>当前生效的并发上限，直接读设置，改设置即时生效。</summary>
    public int MaxConcurrentDownloads => Math.Clamp(_settings.MaxConcurrentDownloads, 1, 8);

    public DownloadManager(LauncherSettings settings)
    {
        _settings = settings;
        Items.CollectionChanged += OnItemsChanged;
        // 用户把并发数调大时，立刻放行排队中的任务，不用等下一个任务结束。
        _settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LauncherSettings.MaxConcurrentDownloads)) Pump();
        };
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
            foreach (BackgroundDownload item in e.NewItems)
                item.PropertyChanged += OnItemPropertyChanged;
        if (e.OldItems is not null)
            foreach (BackgroundDownload item in e.OldItems)
                item.PropertyChanged -= OnItemPropertyChanged;
        Changed?.Invoke();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // ActiveCount 只依赖 State，避免进度刷新时高频广播。
        if (e.PropertyName == nameof(BackgroundDownload.State)) Changed?.Invoke();
    }

    /// <summary>入队一个后台下载；work 通过 item.Progress / item.StatusText 回报进度，ct 用于取消。</summary>
    public BackgroundDownload Enqueue(string name, Func<BackgroundDownload, CancellationToken, Task> work)
    {
        if (_stopped) throw new InvalidOperationException("启动器正在退出，不能再新建下载任务");
        var item = new BackgroundDownload { Name = name, State = BgDownloadState.Queued };
        Items.Insert(0, item);
        lock (_sync) _pending.Enqueue(new PendingJob(item, work));
        Pump();
        return item;
    }

    /// <summary>按并发上限放行排队任务。可从 UI 线程或任务结束的后台线程调用，内部只用 _sync 保护的数据。</summary>
    private void Pump()
    {
        if (_stopped) return;
        List<PendingJob> start = [];
        lock (_sync)
        {
            while (_running < MaxConcurrentDownloads && _pending.Count > 0)
            {
                var job = _pending.Dequeue();
                // 取消 / 移除会把排队任务标记为 Cancelled，这里直接跳过，不会跑到已删任务。
                if (job.Item.State != BgDownloadState.Queued) continue;
                _running++;
                start.Add(job);
            }
        }

        foreach (var job in start) _ = RunAsync(job.Item, job.Work);
    }

    private async Task RunAsync(BackgroundDownload item, Func<BackgroundDownload, CancellationToken, Task> work)
    {
        using var cts = new CancellationTokenSource();
        item.AttachCts(cts);
        try
        {
            // 出队后、附加 CTS 之前可能已被取消或移除：此时不能再启动任务，
            // 否则用户已取消的下载仍会跑完并继续写文件。finally 仍会释放并发槽。
            if (item.State != BgDownloadState.Queued) return;
            item.State = BgDownloadState.Active;

            await work(item, cts.Token);
            if (item.State == BgDownloadState.Active)
                item.State = BgDownloadState.Completed;
        }
        catch (OperationCanceledException)
        {
            item.State = BgDownloadState.Cancelled;
        }
        catch (Exception ex)
        {
            item.State = BgDownloadState.Failed;
            item.StatusText = ex.Message;
        }
        finally
        {
            item.DetachCts();
            lock (_sync) _running--;
            Pump();
        }
    }

    public void Cancel(BackgroundDownload item)
    {
        item.Cancel();
        DropPending(item);
    }

    /// <summary>移除一条任务（若还在运行先取消；排队中的会被标记为已取消，调度器自动跳过）。</summary>
    public void Remove(BackgroundDownload item)
    {
        if (item.State is BgDownloadState.Active or BgDownloadState.Queued)
            item.Cancel();
        DropPending(item);
        Items.Remove(item);
    }

    /// <summary>把已取消 / 移除的任务从排队队列里剔除，避免它一直占位。</summary>
    private void DropPending(BackgroundDownload item)
    {
        lock (_sync)
            _pending = new Queue<PendingJob>(_pending.Where(j => !ReferenceEquals(j.Item, item)));
    }

    /// <summary>清空已结束的任务。</summary>
    public void ClearFinished()
    {
        foreach (var i in Items.ToArray())
        {
            if (i.State is BgDownloadState.Completed or BgDownloadState.Failed or BgDownloadState.Cancelled)
                Items.Remove(i);
        }
    }

    /// <summary>
    /// 9(b) 退出用：取消所有排队 / 进行中的任务，并阻止 Pump 再放行新任务。
    /// 取消是「发信号」而非杀进程；真正残留的子进程由 ChildProcessRegistry.KillAll 兜底。
    /// </summary>
    public void CancelAll()
    {
        _stopped = true;
        lock (_sync) _pending.Clear();
        foreach (var i in Items.ToArray()) i.Cancel();
        Changed?.Invoke();
    }

    private volatile bool _stopped;
}

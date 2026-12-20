using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using PCL.Neo.Messages;
using PCL.Neo.ViewModels.Setup;

namespace PCL.Neo.Views.Setup;

public partial class SetupSubView : UserControl
{
    private SetupSubViewModel? _vm;

    /// <summary>分类淡入时长（PCL 的切换是短促淡入，不宜过长）。</summary>
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(180);

    public SetupSubView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachVm();
        WeakReferenceMessenger.Default.Register<FocusPlayerNameMessage>(this,
            static (r, _) => ((SetupSubView)r).FocusPlayerName());
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        WeakReferenceMessenger.Default.Unregister<FocusPlayerNameMessage>(this);
        base.OnDetachedFromVisualTree(e);
        DetachVm();
    }

    /// <summary>首页「切换账号」跳过来后，让玩家名输入框直接可以打字。</summary>
    private void FocusPlayerName() => Dispatcher.UIThread.Post(() =>
    {
        if (_vm is { Panel: 21 }) PlayerNameTextBox.Focus();
    });

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        AttachVm();
    }

    private void AttachVm()
    {
        DetachVm();
        _vm = DataContext as SetupSubViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnVmPropertyChanged;
    }

    private void DetachVm()
    {
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = null;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SetupSubViewModel.Panel)) return;
        // 面板用 IsVisible 退出布局（消除底部空白滚动区），
        // 但 IsVisible 是瞬时的，所以对新显示的面板补一次淡入，避免「突然弹出」。
        if (_vm is { EnablePageAnimation: true })
            Dispatcher.UIThread.Post(FadeInVisiblePanel, DispatcherPriority.Loaded);
    }

    private void FadeInVisiblePanel()
    {
        foreach (var child in ContentRoot.Children)
        {
            if (child is not Control { IsVisible: true } c) continue;
            c.Transitions = new Transitions
            {
                new DoubleTransition { Property = Visual.OpacityProperty, Duration = FadeDuration }
            };
            c.Opacity = 0;
            Dispatcher.UIThread.Post(() => c.Opacity = 1, DispatcherPriority.Loaded);
        }
    }
}

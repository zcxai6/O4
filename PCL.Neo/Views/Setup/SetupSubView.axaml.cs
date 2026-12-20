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

    /// <summary>分类面板切换的透明度过渡（交叉淡化）。动画开关关闭时置 null。</summary>
    private static readonly Transitions SwitchTransitions = new()
    {
        new DoubleTransition
        {
            Property = Visual.OpacityProperty,
            Duration = TimeSpan.FromMilliseconds(200)
        }
    };

    public SetupSubView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachVm();
        ApplySwitchTransitions();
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
        if (_vm is { Panel: 0 }) PlayerNameTextBox.Focus();
    });

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        AttachVm();
        ApplySwitchTransitions();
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

    /// <summary>
    /// 动画开关变化时同步过渡：关闭时彻底移除 Transitions（切换瞬时完成），
    /// 开启时恢复 200ms 交叉淡化。VM 已把 Settings 的两个开关合并转发为 EnablePageAnimation。
    /// </summary>
    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SetupSubViewModel.EnablePageAnimation))
            ApplySwitchTransitions();
    }

    private void ApplySwitchTransitions()
    {
        var on = _vm is null || _vm.EnablePageAnimation;
        foreach (var child in ContentRoot.Children)
            child.Transitions = on ? SwitchTransitions : null;
    }
}

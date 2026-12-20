using System;

namespace PCL.Neo.Services;

/// <summary>
/// 左侧导航的选中分类状态。设置页 / 其他页各持有一个派生单例，
/// 让左右两个 ViewModel 共享「当前选中项」而不互相持有引用。
/// </summary>
public abstract class SideNavSession
{
    private int _category = -1;

    public int Category
    {
        get => _category;
        set
        {
            if (_category == value) return;
            _category = value;
            Changed?.Invoke(value);
        }
    }

    public event Action<int>? Changed;
}

/// <summary>设置页左侧分类状态。</summary>
public sealed class SetupSession : SideNavSession;

/// <summary>其他页左侧分类状态。</summary>
public sealed class OtherSession : SideNavSession;

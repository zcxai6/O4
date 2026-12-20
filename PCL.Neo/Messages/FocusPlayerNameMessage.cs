namespace PCL.Neo.Messages;

/// <summary>
/// 首页「切换账号」→ 设置页「启动选项」→ 玩家名输入框的定位请求。
/// 由 HomeViewModel 发出，SetupSubView 在视觉树上接收并聚焦输入框。
/// </summary>
public sealed class FocusPlayerNameMessage;

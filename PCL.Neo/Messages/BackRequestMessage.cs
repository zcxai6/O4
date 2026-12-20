namespace PCL.Neo.Messages;

/// <summary>统一返回请求：详情页 / 依赖跳转先认领，没人认领才退回主导航历史。</summary>
public sealed class BackRequestMessage
{
    public bool Handled { get; set; }
}

using System.Windows.Forms;

namespace LowAegis.App.Controls;

/// <summary>
/// 双缓冲 DataGridView。
/// 进程列表等高频刷新的表格若只做局部重绘，未走双缓冲时会在滚动到底部时短暂露出
/// 一条空白底边（每 2 秒刷新闪一下）；开启双缓冲后整帧提交，不再出现中间态。
/// </summary>
public sealed class BufferedDataGridView : DataGridView
{
    public BufferedDataGridView()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }
}

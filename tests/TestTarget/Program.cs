// LowAegis 测试目标进程：一个主线程 + 15 个轻量工作线程，供调度引擎测试使用。
// 不访问网络、不修改系统，只用于让引擎有真实的进程/线程可供施加与还原调度属性。
using System;
using System.Threading;

var sink = new long[16];
for (int i = 0; i < 15; i++)
{
    int id = i;
    var worker = new Thread(() =>
    {
        ulong x = (ulong)(id + 1);
        while (true)
        {
            for (int k = 0; k < 200000; k++) x = x * 1103515245 + 12345;
            sink[id] = (long)x;
            Thread.Sleep(1);
        }
    }) { IsBackground = true, Name = $"Worker {id}" };
    worker.Start();
}

Thread.Sleep(Timeout.Infinite);

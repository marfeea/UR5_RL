using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DefaultNamespace;
using DefaultNamespace.SocketServer;
using UnityEngine;
using MessagePack;
using MessagePack.Resolvers;

public class MsgServer
{
    public readonly int Port;

    private Socket _listen;
    private Socket _client;
    private Thread _acceptThread;
    private Thread _ioThread;
    private volatile bool _running;

    public CameraManager CameraMgr;
    public MoveController MoveCon;

    public MsgServer(int port = 9000)
    {
        Port = port;
    }

    // Unity 主线程派发（如需操作 Unity 对象）
    private readonly ConcurrentQueue<Action> _mainThreadQueue = new ConcurrentQueue<Action>();

    // 路由表：method -> handler
    private Dictionary<string, Func<object[], object>> _rpcHandlers;

    // 用于 object[] 混合类型（int/float/string/list/dict）
    private static readonly MessagePackSerializerOptions MpOptions =
        MessagePackSerializerOptions.Standard.WithResolver(TypelessContractlessStandardResolver.Instance);

    public void Init()
    {
        // 注册 RPC 方法
        // Dict key-string方法名
        // Dict value-Func方法体
        // 
        _rpcHandlers = new Dictionary<string, Func<object[], object>>(StringComparer.Ordinal)
        {
            { "test", HandleTest },
            { "move", HandleMove },
            { "reset" , HandleReset },
            { "getImage", HandleGetImage },
            { "computeReward", HandleComputeReward},
            { "isDone", HandleDone},
            { "isCollision", HandleCollision},
        };

        StartServer();
    }


    public void OnUpdate()
    {
        while (_mainThreadQueue.TryDequeue(out var act))
        {
            try { act?.Invoke(); }
            catch (Exception e) { Debug.LogError($"[MsgpackRPC] MainThread action error: {e}"); }
        }
    }

    public void Stop()
    {
        StopServer();
    }

    /// <summary>
    /// 开启服务
    /// </summary>
    private void StartServer()
    {
        if (_running) return;

        _running = true;
        _listen = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        _listen.Bind(new IPEndPoint(IPAddress.Any, Port));
        _listen.Listen(1);

        _acceptThread = new Thread(AcceptLoop) { IsBackground = true };
        _acceptThread.Start();

        Debug.Log($"[MsgpackRPC] Listening on 0.0.0.0:{Port}");
    }
    
    /// <summary>
    /// 关闭服务
    /// </summary>
    private void StopServer()
    {
        _running = false;

        try { _client?.Shutdown(SocketShutdown.Both); } catch { }
        try { _client?.Close(); } catch { }
        _client = null;

        try { _listen?.Close(); } catch { }
        _listen = null;

        try { _acceptThread?.Join(200); } catch { }
        try { _ioThread?.Join(200); } catch { }

        Debug.Log("[MsgpackRPC] Stopped");
    }

    /// <summary>
    /// 开启侦听
    /// </summary>
    private void AcceptLoop()
    {
        while (_running)
        {
            try
            {
                var c = _listen.Accept();

                // 单客户端：替换旧连接
                if (_client != null)
                {
                    try { _client.Shutdown(SocketShutdown.Both); } catch { }
                    try { _client.Close(); } catch { }
                }
                _client = c;

                Debug.Log($"[MsgpackRPC] Client connected: {_client.RemoteEndPoint}");

                // 开个新线程处理IO
                _ioThread = new Thread(IoLoop) { IsBackground = true };
                _ioThread.Start();
            }
            catch (SocketException)
            {
                if (_running) Debug.LogError("[MsgpackRPC] Accept socket exception");
                break;
            }
            catch (Exception e)
            {
                if (_running) Debug.LogError($"[MsgpackRPC] Accept error: {e}");
            }
        }
    }

    /// <summary>
    /// Msgpack-RPC over TCP framing:
    /// [4 bytes big-endian length][msgpack payload bytes]
    /// payload is msgpack array:
    /// - Request: [0, msgid, method(string), params(array)]
    /// - Response:[1, msgid, error, result]
    /// </summary>
    private void IoLoop()
    {
        var s = _client;
        if (s == null) return;

        try
        {
            while (_running && s.Connected)
            {
                // 1) 读长度前缀（4字节大端）
                var lenPrefix = ReadExact(s, 4);
                if (lenPrefix == null) break;

                int bodyLen = ReadInt32BigEndian(lenPrefix);
                if (bodyLen <= 0 || bodyLen > 10 * 1024 * 1024)
                {
                    Debug.LogError($"[MsgpackRPC] Invalid bodyLen={bodyLen}, closing.");
                    break;
                }

                // 2) 读 msgpack payload
                var payload = ReadExact(s, bodyLen);
                if (payload == null) break;

                // 3) 解包：期望 object[]，形如 [0, msgid, method, params]
                object[] arr;
                try
                {
                    arr = MessagePackSerializer.Deserialize<object[]>(payload, MpOptions);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[MsgpackRPC] Deserialize failed: {e}");
                    break;
                }

                // 4) 解析消息类型
                if (arr == null || arr.Length < 1)
                {
                    Debug.LogError("[MsgpackRPC] Empty message");
                    continue;
                }

                int msgType = Convert.ToInt32(arr[0]); // 0=request,1=response,2=notify

                if (msgType == 0)
                {
                    // Request: [0, msgid, method, params]
                    HandleRequest(s, arr);
                }
                else if (msgType == 2)
                {
                    // Notification: [2, method, params]（不回包）
                    HandleNotification(arr);
                }
                else
                {
                    // 作为 server 一般不会收到 response
                    Debug.LogWarning($"[MsgpackRPC] Unexpected msgType={msgType}");
                }
            }
        }
        catch (Exception e)
        {
            if (_running) Debug.LogError($"[MsgpackRPC] IoLoop error: {e}");
        }
        finally
        {
            Debug.Log("[MsgpackRPC] Client disconnected.");
            try { s.Close(); } catch { }
            if (ReferenceEquals(_client, s)) _client = null;
        }
    }

    
    
    /// <summary>
    /// 处理请求
    /// </summary>
    private void HandleRequest(Socket s, object[] req)
    {
        if (req.Length < 4)
        {
            Debug.LogError("[MsgpackRPC] Bad request length");
            return;
        }

        // 请求
        int msgid = Convert.ToInt32(req[1]);
        string method = req[2]?.ToString();
        object[] @params = req[3] as object[] ?? Array.Empty<object>();

        object errorObj = null;
        object resultObj = null;

        try
        {
            if (string.IsNullOrEmpty(method))
                throw new Exception("method is null/empty");

            if (!_rpcHandlers.TryGetValue(method, out var handler))
                throw new Exception($"method not found: {method}");

            // 执行方法（如需操作 Unity，建议 enqueue 到主线程）
            resultObj = handler(@params);
        }
        catch (Exception e)
        {
            // 按 msgpack-rpc 习惯，error 非空表示错误
            errorObj = e.Message;
            resultObj = null;
        }

        // Response: [1, msgid, error, result]
        var respArr = new object[] { 1, msgid, errorObj, resultObj };
        var respPayload = MessagePackSerializer.Serialize(respArr, MpOptions);

        SendFrame(s, respPayload);
    }

    
    private void HandleNotification(object[] msg)
    {
        // [2, method, params] 这里做最小打印
        if (msg.Length >= 2)
        {
            string method = msg[1]?.ToString();
            Debug.Log($"[MsgpackRPC] Notification method={method}");
        }
    }

    #region RPC Methods

    /// <summary>
    /// Python: client.call("test") 或 client.call("test", 123)
    /// 返回：string
    /// </summary>
    private object HandleTest(object[] ps)
    {
        // 示例：把参数打印出来（注意：后台线程，不要直接操作 Unity 对象）
        Debug.Log($"TrainModule: 收到测试命令, 参数为={ps?.Length ?? 0}");

        // 如果要在 Unity 主线程操作对象：
        _mainThreadQueue.Enqueue(() => {  });

        if (ps != null && ps.Length > 0)
        {
            return $"OK param0={ps[0]}";
        }
        return "OK";
    }

    private object HandleMove(object[] ps)
    {
        Debug.Log($"TrainModule: 收到运动命令 运动长度 x:{ps[0]} y:{ps[1]} z:{ps[2]}");
        var input = new Vector3(
            float.Parse(ps[0].ToString()),
            float.Parse(ps[1].ToString()),
            float.Parse(ps[2].ToString())
            );
        var task = MainThreadDispatcher.Run(() => MoveCon.ModifyDH(input));
        task.Wait();
        return "OK";
    }
    
    /// <summary>
    /// 处理信息的rpc方法，下方的是调用方法
    /// </summary>
    private object HandleGetImage(object[] arg)
    {
        Debug.Log($"TrainModule: 获取图片命令");
        return GetImage();
    }

    /// <summary>
    /// 重置所有状态，进入下一回合
    /// </summary>
    private object HandleReset(object[] arg)
    {
        Debug.Log($"TrainModule: 收到重置命令");
        var task = MainThreadDispatcher.Run(() => MoveCon.ResetAll());
        task.Wait();
        return "OK";
    }

    private object HandleComputeReward(object[] arg)
    {
        //todo 完善剩下的部分
        var task = MainThreadDispatcher.Run(() => MoveCon.ComputeReward());
        return task.Result;
    }
    
    private object HandleDone(object[] ps)
    {
        Debug.Log($"TrainModule: 收到检测任务完成命令 {MoveCon.isTerminal}");
        return MoveCon.isTerminal;
    }
    
    private object HandleCollision(object[] ps)
    {
        Debug.Log($"TrainModule: 收到检测碰撞命令 {MoveCon.isCollision}");
        return MoveCon.isCollision;
    }
    
    #endregion


    #region Tools
    private static void SendFrame(Socket s, byte[] payload)
    {
        // 4-byte big-endian length prefix
        byte[] prefix = new byte[4];
        WriteInt32BigEndian(prefix, payload.Length);

        // sendall
        s.Send(prefix);
        s.Send(payload);
    }

    private static byte[] ReadExact(Socket s, int n)
    {
        byte[] buf = new byte[n];
        int offset = 0;
        while (offset < n)
        {
            int r = s.Receive(buf, offset, n - offset, SocketFlags.None);
            if (r <= 0) return null; // disconnected
            offset += r;
        }
        return buf;
    }

    private static int ReadInt32BigEndian(byte[] b)
    {
        // b.Length == 4
        return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
    }

    private static void WriteInt32BigEndian(byte[] b, int v)
    {
        b[0] = (byte)((v >> 24) & 0xFF);
        b[1] = (byte)((v >> 16) & 0xFF);
        b[2] = (byte)((v >> 8) & 0xFF);
        b[3] = (byte)(v & 0xFF);
    }
    
    /// <summary>
    /// 处理获取图片信息
    /// </summary>
    public object GetImage()
    {
        // 只传一个函数：把“必须在主线程启动协程的异步任务”派发到主线程执行
        var task = MainThreadDispatcher.RunAsync(() => CameraMgr.CaptureCameraBytesCoroutineStyle());

        // 你现在仍在子线程里：同步等待
        if (task.Wait(TimeSpan.FromSeconds(5)))
            return task.Result;

        Debug.LogError("CameraModule: 获取图片超时");
        return null;
    }
    #endregion tools
}

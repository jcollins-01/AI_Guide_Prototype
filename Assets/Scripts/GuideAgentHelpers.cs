using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

public static class GuideAgentHelpers
{
    public static byte[] ConvertFloatsToPcm16(float[] samples)
    {
        if (samples == null || samples.Length == 0) return Array.Empty<byte>();

        byte[] bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            float clamped = Mathf.Clamp(samples[i], -1f, 1f);
            short val = (short)(clamped * 32767f);
            bytes[i * 2] = (byte)(val & 0xff);
            bytes[i * 2 + 1] = (byte)((val >> 8) & 0xff);
        }
        return bytes;
    }

    public static float[] ConvertPcm16ToFloats(byte[] pcmBytes)
    {
        if (pcmBytes == null || pcmBytes.Length < 2) return Array.Empty<float>();

        int sampleCount = pcmBytes.Length / 2;
        float[] floats = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            short val = BitConverter.ToInt16(pcmBytes, i * 2);
            floats[i] = val / 32768f;
        }
        return floats;
    }

    public static async Task SendJsonAsync(ClientWebSocket socket, object payload, CancellationToken token = default)
    {
        if (socket == null || socket.State != WebSocketState.Open) return;

        string json = JsonConvert.SerializeObject(payload);
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, token);
    }
}
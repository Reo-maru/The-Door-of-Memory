using System;
using System.IO;
using UnityEngine;

public static class WavUtility
{
    public static byte[] FromAudioClip(AudioClip clip)
    {
        float[] samples = new float[clip.samples * clip.channels];
        clip.GetData(samples, 0);

        byte[] pcmData = ConvertToPCM16(samples);

        using (MemoryStream stream = new MemoryStream())
        {
            WriteWavHeader(stream, clip.channels, clip.frequency, pcmData.Length);
            stream.Write(pcmData, 0, pcmData.Length);
            return stream.ToArray();
        }
    }

    private static byte[] ConvertToPCM16(float[] samples)
    {
        byte[] pcm = new byte[samples.Length * 2];

        for (int i = 0; i < samples.Length; i++)
        {
            short value = (short)Mathf.Clamp(samples[i] * short.MaxValue, short.MinValue, short.MaxValue);
            byte[] bytes = BitConverter.GetBytes(value);

            pcm[i * 2] = bytes[0];
            pcm[i * 2 + 1] = bytes[1];
        }

        return pcm;
    }

    private static void WriteWavHeader(Stream stream, int channels, int sampleRate, int dataLength)
    {
        int byteRate = sampleRate * channels * 2;

        WriteString(stream, "RIFF");
        WriteInt(stream, 36 + dataLength);
        WriteString(stream, "WAVE");

        WriteString(stream, "fmt ");
        WriteInt(stream, 16);
        WriteShort(stream, 1);
        WriteShort(stream, (short)channels);
        WriteInt(stream, sampleRate);
        WriteInt(stream, byteRate);
        WriteShort(stream, (short)(channels * 2));
        WriteShort(stream, 16);

        WriteString(stream, "data");
        WriteInt(stream, dataLength);
    }

    private static void WriteString(Stream stream, string text)
    {
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteInt(Stream stream, int value)
    {
        byte[] bytes = BitConverter.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteShort(Stream stream, short value)
    {
        byte[] bytes = BitConverter.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
    }
}
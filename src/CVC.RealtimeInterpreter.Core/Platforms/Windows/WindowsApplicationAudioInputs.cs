using System.Diagnostics;
using CVC.RealtimeInterpreter.Core.Audio;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace CVC.RealtimeInterpreter.Core.Platforms.Windows;

internal static class WindowsApplicationAudioInputs
{
    public static IReadOnlyList<AudioInputDevice> Enumerate(MMDeviceEnumerator enumerator)
    {
        Dictionary<string, AudioInputDevice> results = [];
        using MMDeviceCollection endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        foreach (MMDevice endpoint in endpoints)
        {
            using (endpoint)
            {
                try
                {
                    var sessions = endpoint.AudioSessionManager.Sessions;
                    for (int index = 0; index < sessions.Count; index++)
                    {
                        using AudioSessionControl session = sessions[index];
                        if (session.IsSystemSoundsSession || session.State == AudioSessionState.AudioSessionStateExpired)
                        {
                            continue;
                        }

                        try
                        {
                            using Process process = Process.GetProcessById(checked((int)session.GetProcessID));
                            if (process.Id == Environment.ProcessId)
                            {
                                continue;
                            }

                            ApplicationAudioInputId id = new(process.Id, process.StartTime.ToUniversalTime().Ticks);
                            string name = process.ProcessName;
                            results.TryAdd(id.ToString(), new(id.ToString(), $"App · {name} (PID {process.Id})"));
                        }
                        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or OverflowException)
                        {
                            // Sessions may outlive their process or belong to an inaccessible process.
                        }
                    }
                }
                catch (Exception exception) when (WindowsAudioInputBackend.IsAudioException(exception))
                {
                    // One disappearing playback endpoint must not hide microphone inputs.
                }
            }
        }

        return results.Values.ToArray();
    }

    public static Process OpenProcess(ApplicationAudioInputId id)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(id.ProcessId);
            if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != id.StartTimeTicks)
            {
                throw new AudioInputException(AudioInputFailure.DeviceUnavailable);
            }

            return process;
        }
        catch (Exception exception)
        {
            process?.Dispose();
            if (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                throw new AudioInputException(AudioInputFailure.DeviceUnavailable, exception);
            }

            throw;
        }
    }
}

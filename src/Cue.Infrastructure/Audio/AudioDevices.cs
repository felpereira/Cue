using NAudio.CoreAudioApi;

namespace Cue.Infrastructure.Audio;

public sealed record MicrophoneInfo(string Id, string Name);

/// <summary>Looks up the Windows audio endpoints used by the capture.</summary>
public static class AudioDevices
{
    public static IReadOnlyList<MicrophoneInfo> ListMicrophones()
    {
        using var enumerator = new MMDeviceEnumerator();
        return enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
            .Select(device =>
            {
                using (device)
                {
                    return new MicrophoneInfo(device.ID, device.FriendlyName);
                }
            })
            .ToList();
    }

    /// <summary>The microphone to record: the saved one, or the Windows default when nothing is saved.</summary>
    public static MMDevice OpenMicrophone(string? deviceId)
    {
        using var enumerator = new MMDeviceEnumerator();
        return string.IsNullOrEmpty(deviceId)
            ? enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
            : enumerator.GetDevice(deviceId);
    }

    /// <summary>Null when the microphone can be opened; otherwise the reason, in Portuguese.</summary>
    public static string? CheckMicrophone(string? deviceId)
    {
        try
        {
            using var device = OpenMicrophone(deviceId);
            return device.State == DeviceState.Active
                ? null
                : $"O microfone {device.FriendlyName} está desativado ou desconectado";
        }
        catch (Exception)
        {
            return string.IsNullOrEmpty(deviceId)
                ? "Nenhum microfone ativo encontrado no Windows"
                : "O microfone escolhido não está disponível (escolha outro em Configurar microfone)";
        }
    }

    /// <summary>Null when there is an output to record the other participants from; otherwise the reason.</summary>
    public static string? CheckSystemAudio()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.State == DeviceState.Active ? null : "A saída de áudio do Windows está desativada";
        }
        catch (Exception)
        {
            return "Nenhuma saída de áudio ativa encontrada (o áudio da reunião não pode ser capturado)";
        }
    }
}

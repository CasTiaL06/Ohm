using BatteryTray.Core;
using BatteryTray.Interop;

namespace BatteryTray.Scan;

/// <summary>
/// Roda os providers que o app ja tem, exatamente como o app roda: uma leitura
/// sob demanda, sem laco. Numa maquina alheia isso quase sempre nao acha nada
/// -- e e' esse o ponto: mostra preto no branco que o suporte atual e'
/// especifico do hardware daqui.
///
/// Desde 2026-11-12 nao usa as configuracoes nem o cache do Ohm instalado:
/// so pergunta os aparelhos que quem roda permitiu no console, e nao grava nada.
/// </summary>
public static class ProvidersScan
{
    public static List<ProviderReadInfo> Collect(List<string> warnings, IEnumerable<string> allowedDevices)
    {
        var result = new List<ProviderReadInfo>();

        try
        {
            var registry = ProviderRegistry.CreateDefault();
            var settings = new Settings { AskAllowedDevices = allowedDevices.ToList() };
            using var service = new ReadingService(registry, new ReadingCache { Persist = false }, settings);
            var refresh = service.Refresh();

            if (refresh.FatalError is { } fatal) warnings.Add($"providers: {fatal}");

            result.AddRange(From(refresh.Devices));
        }
        catch (Exception ex)
        {
            warnings.Add($"providers: {ex.GetType().Name}: {ex.Message}");
        }

        return result;
    }

    /// <summary>
    /// Aparelhos presentes para os quais a leitura pode requerer uma consulta.
    /// </summary>
    public static List<(string Key, string Label)> DevicesThatAsk(IReadOnlyList<HidCollection> collections, ProviderRegistry registry) =>
        collections
            .Where(c => HidRequest.CanAsk(c) && registry.StandaloneProviders.Any(p => p.Handles(c.Vid, c.Pid)))
            .GroupBy(HidRequest.ConsentKey, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                string product = g.Select(c => Known.Name(c.Vid, c.Pid) ?? c.Product).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))
                    ?? registry.StandaloneProviders.First(p => p.Handles(g.First().Vid, g.First().Pid)).Name;
                return (g.Key, product.Trim());
            })
            .ToList();

    /// <summary>
    /// Os aparelhos de uma leitura que ja aconteceu. Dentro do Ohm e' isto que
    /// entra no relatorio: ler de novo so para o arquivo repetiria perguntas.
    /// </summary>
    public static IEnumerable<ProviderReadInfo> From(IEnumerable<DeviceEntry> devices, Func<string, string?>? waitingVid = null)
    {
        waitingVid ??= HidRequest.WaitingVid;
        return devices.Select(device => new ProviderReadInfo
        {
            DisplayName = device.DisplayName,
            HardwareId = device.HardwareId,
            Provider = device.ProviderName,
            Status = device.Reading.Status.ToString(),
            Value = device.Reading.Status == ReadingStatus.Charging ? "carregando"
                : device.EffectivePercent is int p ? $"{p}%"
                : device.EffectiveLevel is { Length: > 0 } lvl ? lvl
                : "--",
            // Sem licenca nada foi perguntado: o "nao respondeu" do provider enganaria a analise (HyperX da #24).
            Detail = device.ShowsAsOther && waitingVid(device.HardwareId) is not null
                ? L.T("marca sem licença para perguntar a bateria; nada foi enviado ao aparelho", "brand not allowed to ask for battery; nothing was sent to the device")
                : device.Reading.Detail,
        });
    }
}

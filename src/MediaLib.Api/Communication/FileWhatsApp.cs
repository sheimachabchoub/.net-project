using System.Threading.Channels;

namespace MediaLib.Api.Communication;

/// <summary>
/// File asynchrone des événements du webhook Meta : le contrôleur vérifie la signature, met le corps en file
/// et répond 200 tout de suite (Meta exige une réponse rapide). Le traitement se fait en arrière-plan.
/// </summary>
public class FileEvenementsWhatsApp
{
    private readonly Channel<string> _file = Channel.CreateUnbounded<string>();

    public void Ajouter(string corps) => _file.Writer.TryWrite(corps);

    public int EnAttente => _file.Reader.Count;

    public ValueTask<string> LireAsync(CancellationToken ct) => _file.Reader.ReadAsync(ct);

    /// <summary>Traite tout ce qui attend (utilisé par les tests et les commandes de démo).</summary>
    public async Task<int> ViderAsync(IServiceScopeFactory scopes, CancellationToken ct = default)
    {
        var n = 0;
        while (_file.Reader.TryRead(out var corps))
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ProcesseurWebhookWhatsApp>().TraiterAsync(corps, ct);
            n++;
        }
        return n;
    }
}

/// <summary>Analyse un corps de webhook et applique chaque message et chaque statut.</summary>
public class ProcesseurWebhookWhatsApp(AnalyseurWebhookWhatsApp analyseur, TraitementMessageEntrant traitement)
{
    public async Task TraiterAsync(string corps, CancellationToken ct = default)
    {
        var (messages, statuts) = analyseur.Analyser(corps);
        foreach (var m in messages) await traitement.MessageRecuAsync(m, ct);
        foreach (var s in statuts) await traitement.StatutRecuAsync(s, ct);
    }
}

/// <summary>Consommateur de la file (BackgroundService). En test (Taches:Mode = manuel), la file est vidée à la main.</summary>
public class ConsommateurFileWhatsApp(FileEvenementsWhatsApp file, IServiceScopeFactory scopes, IConfiguration config, ILogger<ConsommateurFileWhatsApp> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(config["Taches:Mode"], "manuel", StringComparison.OrdinalIgnoreCase)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            string corps;
            try
            {
                corps = await file.LireAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ProcesseurWebhookWhatsApp>().TraiterAsync(corps, stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Événement WhatsApp non traité.");
            }
        }
    }
}

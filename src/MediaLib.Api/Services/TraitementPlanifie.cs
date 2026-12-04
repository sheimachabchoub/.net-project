using MediaLib.Api.Configuration;
using MediaLib.Api.Data;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediaLib.Api.Services;

/// <summary>
/// Les tâches automatiques : détection des échéances, envoi (et réessai) des relances, expiration des réservations,
/// résumé quotidien, purge des vieux messages. Le planificateur les appelle à heures fixes ; le bouton
/// « Lancer le traitement maintenant » et les commandes de démo les appellent à la demande.
/// </summary>
public class TraitementPlanifie(
    RelanceService relances,
    ReservationService reservations,
    ResumeSituation resume,
    PurgeMessages purge,
    ILogger<TraitementPlanifie> logger)
{
    /// <summary>Passage complet à la demande : détection, envoi, expiration.</summary>
    public async Task<TraitementRelancesDto> ExecuterAsync(CancellationToken ct = default)
    {
        var detectees = await DetecterAsync(ct);
        var (envoyees, echecs) = await relances.TraiterAsync(ct);
        var expirees = await reservations.ExpirerReservationsAsync(ct);
        logger.LogInformation("Traitement : {Detectees} relance(s) détectée(s), {Envoyees} envoyée(s), {Echecs} en échec, {Expirees} réservation(s) expirée(s).",
            detectees, envoyees, echecs, expirees);
        return new TraitementRelancesDto(detectees, envoyees, echecs, expirees);
    }

    public async Task<int> DetecterAsync(CancellationToken ct = default) => (await relances.DetecterAsync(ct)).Values.Sum();

    public Task<(int Envoyees, int EnEchec)> EnvoyerAsync(CancellationToken ct = default) => relances.TraiterAsync(ct);

    public Task<int> ExpirerAsync(CancellationToken ct = default) => reservations.ExpirerReservationsAsync(ct);

    public async Task<string> ResumeAsync(CancellationToken ct = default) => (await resume.PublierAsync(ct)).Resultat ?? string.Empty;

    public Task<int> PurgerAsync(CancellationToken ct = default) => purge.ExecuterAsync(ct);
}

/// <summary>Calcul des prochaines exécutions (heures fixes dans un fuseau donné). Classe pure, testée unitairement.</summary>
public static class Calendrier
{
    public static TimeZoneInfo Fuseau(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>Prochain instant, strictement après <paramref name="apres"/>, où l'heure locale vaut <paramref name="heure"/>.</summary>
    public static DateTimeOffset ProchaineQuotidienne(DateTimeOffset apres, TimeOnly heure, TimeZoneInfo fuseau)
    {
        var local = TimeZoneInfo.ConvertTime(apres, fuseau);
        var candidat = local.Date + heure.ToTimeSpan();
        if (candidat <= local.DateTime) candidat = candidat.AddDays(1);
        return new DateTimeOffset(candidat, fuseau.GetUtcOffset(candidat));
    }

    /// <summary>Prochain jour <paramref name="jour"/> du mois à <paramref name="heure"/>, strictement après <paramref name="apres"/>.</summary>
    public static DateTimeOffset ProchaineMensuelle(DateTimeOffset apres, int jour, TimeOnly heure, TimeZoneInfo fuseau)
    {
        var local = TimeZoneInfo.ConvertTime(apres, fuseau);
        var candidat = new DateTime(local.Year, local.Month, jour) + heure.ToTimeSpan();
        if (candidat <= local.DateTime) candidat = candidat.AddMonths(1);
        return new DateTimeOffset(candidat, fuseau.GetUtcOffset(candidat));
    }
}

/// <summary>
/// Planificateur (BackgroundService) : vérifie chaque minute quelles tâches sont dues, selon l'horloge de l'application
/// (donc aussi l'horloge de démo). Heures par défaut : détection 9 h, résumé 8 h 30, envoi toutes les 5 min,
/// expiration des réservations toutes les heures, purge le 1er du mois à 3 h.
/// </summary>
public class Planificateur(IServiceScopeFactory scopes, IOptions<PlanificateurOptions> options, TimeProvider horloge, ILogger<Planificateur> logger) : BackgroundService
{
    private sealed record Tache(string Nom, Func<DateTimeOffset, DateTimeOffset> Suivante, Func<TraitementPlanifie, CancellationToken, Task<string>> Action)
    {
        public DateTimeOffset Prochaine { get; set; }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Actif)
        {
            logger.LogInformation("Planificateur désactivé (Planificateur:Actif=false).");
            return;
        }
        var fuseau = Calendrier.Fuseau(o.Fuseau);
        var taches = new List<Tache>
        {
            new("détection des échéances", t => Calendrier.ProchaineQuotidienne(t, o.HeureDetection, fuseau),
                async (s, ct) => $"{await s.DetecterAsync(ct)} relance(s) créée(s)"),
            new("envoi des relances", t => t.AddMinutes(o.IntervalleEnvoiMinutes),
                async (s, ct) => { var (e, x) = await s.EnvoyerAsync(ct); return $"{e} envoyée(s), {x} en échec"; }),
            new("expiration des réservations", t => t.AddMinutes(o.IntervalleExpirationMinutes),
                async (s, ct) => $"{await s.ExpirerAsync(ct)} réservation(s) expirée(s)"),
            new("résumé quotidien", t => Calendrier.ProchaineQuotidienne(t, o.HeureResume, fuseau),
                async (s, ct) => { await s.ResumeAsync(ct); return "résumé publié"; }),
            new("purge des messages", t => Calendrier.ProchaineMensuelle(t, o.JourPurge, o.HeurePurge, fuseau),
                async (s, ct) => $"{await s.PurgerAsync(ct)} message(s) supprimé(s)"),
        };
        var maintenant = horloge.GetUtcNow();
        foreach (var t in taches) t.Prochaine = t.Suivante(maintenant);

        if (o.AuDemarrage)
            await ExecuterAsync("rattrapage au démarrage", async (s, ct) => { var r = await s.ExecuterAsync(ct); return $"{r.Detectees} détectée(s), {r.Envoyees} envoyée(s)"; }, stoppingToken);

        using var minuterie = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await minuterie.WaitForNextTickAsync(stoppingToken))
        {
            maintenant = horloge.GetUtcNow();
            foreach (var t in taches.Where(t => maintenant >= t.Prochaine))
            {
                await ExecuterAsync(t.Nom, t.Action, stoppingToken);
                t.Prochaine = t.Suivante(maintenant);
            }
        }
    }

    private async Task ExecuterAsync(string nom, Func<TraitementPlanifie, CancellationToken, Task<string>> action, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var bilan = await action(scope.ServiceProvider.GetRequiredService<TraitementPlanifie>(), ct);
            logger.LogInformation("Tâche planifiée « {Tache} » : {Bilan}", nom, bilan);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Une erreur ponctuelle n'arrête pas le planificateur : le passage suivant réessaiera.
            logger.LogError(e, "Échec de la tâche planifiée « {Tache} ».", nom);
        }
    }
}

/// <summary>Résumé de la situation (retards, échéances, réservations, décisions, conversations à reprendre).</summary>
public class ResumeSituation(MediaLibDbContext db, EmpruntService emprunts, JournalDecisions journal, TimeProvider horloge)
{
    public sealed record Resume(
        DateOnly Jour, int Retards, int EcheancesProches, int ReservationsEnAttente, int ReservationsMisesDeCote,
        int DecisionsEnAttente, int ConversationsHumain, IReadOnlyList<string> LignesRetards, IReadOnlyList<string> LignesEcheances);

    public async Task<Resume> CalculerAsync(CancellationToken ct = default)
    {
        var aujourdhui = horloge.Aujourdhui();
        var retards = await emprunts.EnRetardAsync(ct);
        var limite = aujourdhui.AddDays(emprunts.Regles.JoursAvantEcheance);
        var echeances = await emprunts.Requete()
            .Where(e => e.DateRetourReelle == null && e.DateRetourPrevue >= aujourdhui && e.DateRetourPrevue <= limite)
            .OrderBy(e => e.DateRetourPrevue).ToListAsync(ct);
        return new Resume(
            aujourdhui,
            retards.Count,
            echeances.Count,
            await db.Reservations.CountAsync(r => r.Statut == StatutReservation.EnAttente, ct),
            await db.Reservations.CountAsync(r => r.Statut == StatutReservation.Notifiee, ct),
            await db.Decisions.CountAsync(d => d.Statut == StatutDecision.EnAttenteValidation, ct),
            await db.Conversations.CountAsync(c => c.Etat == EtatConversation.Humain, ct),
            retards.Take(10).Select(e => $"- {e.Utilisateur.NomComplet} : « {e.Livre.Titre} », {e.JoursRetard(aujourdhui)} jour(s) de retard").ToList(),
            echeances.Take(10).Select(e => $"- {e.Utilisateur.NomComplet} : « {e.Livre.Titre} » à rendre le {e.DateRetourPrevue:dd/MM/yyyy}").ToList());
    }

    public static string EnTexte(Resume r)
    {
        var texte = $"Situation du {r.Jour:dd/MM/yyyy} : {r.Retards} emprunt(s) en retard, {r.EcheancesProches} échéance(s) proche(s), "
                    + $"{r.ReservationsEnAttente} réservation(s) en attente et {r.ReservationsMisesDeCote} mise(s) de côté, "
                    + $"{r.DecisionsEnAttente} décision(s) à valider, {r.ConversationsHumain} conversation(s) à reprendre.";
        if (r.LignesRetards.Count > 0) texte += "\nRetards :\n" + string.Join('\n', r.LignesRetards);
        if (r.LignesEcheances.Count > 0) texte += "\nÉchéances proches :\n" + string.Join('\n', r.LignesEcheances);
        return texte;
    }

    public async Task<string> TexteAsync(CancellationToken ct = default) => EnTexte(await CalculerAsync(ct));

    /// <summary>Publie le résumé quotidien dans le journal des décisions (affiché sur le tableau de bord).</summary>
    public async Task<Domain.DecisionAgent> PublierAsync(CancellationToken ct = default)
    {
        var r = await CalculerAsync(ct);
        var d = journal.Ouvrir("Planificateur : résumé quotidien", PolitiqueActions.ResumeQuotidien, StatutDecision.Executee);
        d.Motif = $"Résumé du {r.Jour:dd/MM/yyyy}";
        d.Resultat = EnTexte(r);
        d.TraiteLe = d.CreeLe;
        d.DonneesJson = JournalDecisions.Json(new { r.Retards, r.EcheancesProches, r.ReservationsEnAttente, r.ReservationsMisesDeCote, r.DecisionsEnAttente, r.ConversationsHumain });
        await db.SaveChangesAsync(ct);
        return d;
    }
}

/// <summary>Purge des messages plus anciens que la durée de conservation (12 mois par défaut).</summary>
public class PurgeMessages(MediaLibDbContext db, JournalDecisions journal, IOptions<ReglesBibliotheque> regles, TimeProvider horloge)
{
    public async Task<int> ExecuterAsync(CancellationToken ct = default)
    {
        var limite = horloge.Maintenant().AddMonths(-regles.Value.ConservationMessagesMois);
        var nb = await db.Messages.Where(m => m.CreeLe < limite).ExecuteDeleteAsync(ct);
        var d = journal.Ouvrir("Planificateur : purge mensuelle", PolitiqueActions.PurgeMessages, StatutDecision.Executee);
        d.Motif = $"Conservation des messages : {regles.Value.ConservationMessagesMois} mois.";
        d.Resultat = $"{nb} message(s) antérieur(s) au {limite:dd/MM/yyyy} supprimé(s).";
        d.TraiteLe = d.CreeLe;
        await db.SaveChangesAsync(ct);
        return nb;
    }
}

using MediaLib.Api.Agent;
using MediaLib.Api.Communication;
using MediaLib.Api.Configuration;
using MediaLib.Api.Data;
using MediaLib.Api.Domain;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MediaLib.Api.Infrastructure;

/// <summary>
/// Commandes de démonstration, lancées avec <c>dotnet run --project src/MediaLib.Api -- &lt;commande&gt;</c>.
/// Elles agissent sur la même base que l'API (qui peut tourner en même temps).
/// </summary>
public static class CommandesConsole
{
    public static readonly string[] Connues = ["demo:date", "demo:relances", "demo:resume", "demo:whatsapp", "demo:statut", "agent:diagnostic"];

    public static bool EstCommande(string[] args) => args.Length > 0 && Connues.Contains(args[0]);

    public const string Aide = """
        Commandes de démonstration :
          demo:date 2026-12-24        fait comme si l'on était le 24/12/2026 (bandeau jaune dans l'application)
          demo:date --reset           revient à la date réelle
          demo:relances               détecte les échéances et envoie les relances tout de suite
          demo:resume                 calcule et publie le résumé quotidien
          demo:whatsapp +216… texte   simule un message WhatsApp entrant (STOP, LIAISON 123456, OUI, question…)
          demo:statut <id> <statut>   simule un statut Meta (sent, delivered, read, failed) pour un message sortant
          agent:diagnostic [question] affiche la configuration de l'agent (jamais la clé) et peut poser une question
        """;

    public static async Task<int> ExecuterAsync(WebApplication app, string commande, string[] args)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        switch (commande)
        {
            case "demo:date":
            {
                var fichier = Path.Combine(app.Environment.ContentRootPath, app.Configuration["Demo:Fichier"] ?? "horloge-demo.json");
                if (args.Length == 0)
                {
                    var decalage = HorlogeDemo.Lire(fichier);
                    Console.WriteLine(decalage == TimeSpan.Zero
                        ? $"Date réelle : {DateTime.Now:dd/MM/yyyy HH:mm}."
                        : $"Date simulée : {DateTime.Now + decalage:dd/MM/yyyy HH:mm} (décalage de {decalage.TotalDays:0.##} jour(s)).");
                }
                else if (args[0] is "--reset" or "reset")
                {
                    HorlogeDemo.Ecrire(fichier, TimeSpan.Zero);
                    Console.WriteLine("Horloge remise à l'heure réelle.");
                }
                else if (DateOnly.TryParse(args[0], System.Globalization.CultureInfo.InvariantCulture, out var date))
                {
                    HorlogeDemo.Ecrire(fichier, HorlogeDemo.CalculerDecalage(date));
                    Console.WriteLine($"Date simulée : {date:dd/MM/yyyy}. L'API en cours d'exécution la prend en compte dans la seconde.");
                }
                else
                {
                    Console.WriteLine("Date invalide. Exemple : demo:date 2026-12-24");
                    return 1;
                }
                return 0;
            }
            case "demo:relances":
            {
                var r = await sp.GetRequiredService<TraitementPlanifie>().ExecuterAsync();
                Console.WriteLine($"{r.Detectees} relance(s) détectée(s), {r.Envoyees} envoyée(s), {r.EnEchec} en échec, {r.ReservationsExpirees} réservation(s) expirée(s).");
                return 0;
            }
            case "demo:resume":
                Console.WriteLine(await sp.GetRequiredService<TraitementPlanifie>().ResumeAsync());
                return 0;
            case "demo:whatsapp":
            {
                if (args.Length < 2)
                {
                    Console.WriteLine("Usage : demo:whatsapp +21650123456 \"texte du message\"");
                    return 1;
                }
                var numero = args[0].TrimStart('+');
                var texte = string.Join(' ', args.Skip(1));
                var horloge = sp.GetRequiredService<TimeProvider>();
                await sp.GetRequiredService<TraitementMessageEntrant>().MessageRecuAsync(
                    new EvenementMessage($"demo-{Guid.NewGuid():N}", numero, texte, horloge.GetUtcNow().ToUnixTimeSeconds()));
                var db = sp.GetRequiredService<MediaLibDbContext>();
                var conversation = await db.Conversations.Where(c => c.Canal == Canal.WhatsApp && c.Telephone == "+" + numero)
                    .OrderByDescending(c => c.DerniereActiviteLe).FirstOrDefaultAsync();
                var reponse = conversation is null ? null : await db.Messages.Where(m => m.ConversationId == conversation.Id && m.Sens == Sens.Sortant)
                    .OrderByDescending(m => m.Id).FirstOrDefaultAsync();
                Console.WriteLine($"Message reçu de +{numero}. État de la conversation : {conversation?.Etat}.");
                Console.WriteLine(reponse is null ? "Aucune réponse envoyée." : $"Réponse ({reponse.Auteur}, {reponse.Statut}, id {reponse.IdentifiantExterne}) :\n{reponse.Contenu}");
                return 0;
            }
            case "demo:statut":
            {
                if (args.Length < 2)
                {
                    Console.WriteLine("Usage : demo:statut <identifiant du message> <sent|delivered|read|failed>");
                    return 1;
                }
                var horloge = sp.GetRequiredService<TimeProvider>();
                await sp.GetRequiredService<TraitementMessageEntrant>().StatutRecuAsync(
                    new EvenementStatut(args[0], args[1], horloge.GetUtcNow().ToUnixTimeSeconds(), args[1] == "failed" ? "Échec simulé" : null));
                var statut = await sp.GetRequiredService<MediaLibDbContext>().Messages.Where(m => m.IdentifiantExterne == args[0]).Select(m => (StatutMessage?)m.Statut).FirstOrDefaultAsync();
                Console.WriteLine(statut is null ? "Message introuvable." : $"Statut du message : {statut}.");
                return 0;
            }
            case "agent:diagnostic":
            {
                var o = sp.GetRequiredService<IOptions<AgentOptions>>().Value;
                var limiteur = sp.GetRequiredService<LimiteurAgent>();
                Console.WriteLine($"Mode : {o.Mode} · Modèle : {o.Modele} · Clé API : {(string.IsNullOrWhiteSpace(o.CleApi) ? "absente" : "présente")}");
                Console.WriteLine($"Limite : {o.MessagesParFenetre} messages / {o.FenetreMinutes} min par demandeur · Plafond quotidien : {o.PlafondQuotidien} (utilisés : {limiteur.AppelsDuJour})");
                if (args.Length == 0) return 0;
                var db = sp.GetRequiredService<MediaLibDbContext>();
                var maintenant = sp.GetRequiredService<TimeProvider>().Maintenant();
                var conversation = new Conversation { Canal = Canal.Web, SessionId = "diagnostic", OuverteLe = maintenant, DerniereActiviteLe = maintenant };
                db.Conversations.Add(conversation);
                var question = string.Join(' ', args);
                await sp.GetRequiredService<ServiceCommunication>().EnregistrerEntrantAsync(conversation, question, null);
                var r = await sp.GetRequiredService<BibliothecaireIA>().RepondreAsync(conversation, question, null, [], "Diagnostic");
                Console.WriteLine($"Moteur utilisé : {r.Moteur} · Outils appelés : {string.Join(", ", r.Outils)}");
                Console.WriteLine(r.Texte);
                return 0;
            }
            default:
                Console.WriteLine(Aide);
                return 1;
        }
    }
}

/// <summary>En-têtes de sécurité de l'API (et CSP stricte sur les routes /api).</summary>
public static class EnTetesSecurite
{
    public static IApplicationBuilder UseEnTetesSecurite(this IApplicationBuilder app) => app.Use(async (http, suite) =>
    {
        var h = http.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        // L'API ne renvoie que du JSON : rien ne doit s'exécuter ni s'afficher dans un cadre.
        // (Scalar, sur /scalar, charge ses scripts depuis un CDN : il n'a pas cette CSP.)
        if (http.Request.Path.StartsWithSegments("/api") || http.Request.Path.StartsWithSegments("/webhook"))
            h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
        await suite();
    });
}

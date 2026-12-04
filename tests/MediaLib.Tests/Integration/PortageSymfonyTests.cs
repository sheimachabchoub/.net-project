using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MediaLib.Api.Communication;
using MediaLib.Api.Data;
using MediaLib.Api.Domain;
using MediaLib.Api.Services;
using MediaLib.Shared;
using MediaLib.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediaLib.Tests.Integration;

/// <summary>Fonctionnalités reprises du projet Symfony (règles du professeur conservées).</summary>
public class PortageSymfonyTests(MediaLibFactory f) : IClassFixture<MediaLibFactory>
{
    private DateOnly Aujourdhui => DateOnly.FromDateTime(f.Horloge.GetUtcNow().UtcDateTime);

    private Task<HttpResponseMessage> Poser(HttpClient c, string texte, string? session = null, bool nouvelle = false) =>
        c.PostJsonAsync("api/agent/messages", new QuestionAgentRequete { Texte = texte, SessionVisiteur = session, Nouvelle = nouvelle });

    private async Task RetardAsync(string utilisateurId)
    {
        var livre = await f.NouveauLivreAsync();
        await f.AvecScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<MediaLibDbContext>();
            db.Emprunts.Add(new Emprunt { LivreId = livre.Id, UtilisateurId = utilisateurId, DateEmprunt = Aujourdhui.AddDays(-30), DateRetourPrevue = Aujourdhui.AddDays(-9) });
            (await db.Livres.FindAsync(livre.Id))!.NbDisponibles--;
            await db.SaveChangesAsync();
        });
    }

    // ------------------------------------------------------------------ emprunt en ligne : motifs de refus

    [Fact]
    public async Task Eligibilite_et_motifs_de_refus()
    {
        var (membre, u) = await f.NouveauMembreAsync();
        var dispo = await f.NouveauLivreAsync(2);
        var ok = await (await membre.GetAsync($"api/livres/{dispo.Id}/eligibilite")).LireAsync<EligibiliteDto>();
        Assert.True(ok.PeutEmprunter);
        Assert.Equal("Ce livre est disponible : inutile de le réserver, vous pouvez l'emprunter.", ok.MotifReservation);

        // Un livre en retard bloque tout nouvel emprunt (règle du projet Symfony, compatible avec celles du professeur).
        await RetardAsync(u.Id);
        var bloque = await (await membre.GetAsync($"api/livres/{dispo.Id}/eligibilite")).LireAsync<EligibiliteDto>();
        Assert.Equal("Rendez d'abord vos livres en retard.", bloque.MotifEmprunt);
        var r = await membre.PostJsonAsync("api/emprunts", new EmpruntRequete { LivreId = dispo.Id });
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);

        var biblio = await (await (await f.BibliothecaireAsync()).GetAsync($"api/livres/{dispo.Id}/eligibilite")).LireAsync<EligibiliteDto>();
        Assert.Equal("Les bibliothécaires enregistrent les prêts depuis la gestion des emprunts.", biblio.MotifEmprunt);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.CreateClient().GetAsync($"api/livres/{dispo.Id}/eligibilite")).StatusCode);
    }

    [Fact]
    public async Task Aucun_exemplaire_et_pret_au_comptoir()
    {
        var (a, ua) = await f.NouveauMembreAsync();
        var (b, _) = await f.NouveauMembreAsync();
        var livre = await f.NouveauLivreAsync(1);
        var biblio = await f.BibliothecaireAsync();

        // Prêt au comptoir : le bibliothécaire désigne l'adhérent par son e-mail.
        var pret = await biblio.PostJsonAsync("api/emprunts", new EmpruntRequete { LivreId = livre.Id, EmailAdherent = ua.Email });
        Assert.Equal(HttpStatusCode.Created, pret.StatusCode);
        Assert.Equal(ua.Id, (await pret.LireAsync<EmpruntDto>()).UtilisateurId);

        var e = await (await b.GetAsync($"api/livres/{livre.Id}/eligibilite")).LireAsync<EligibiliteDto>();
        Assert.Equal("Aucun exemplaire n'est disponible : vous pouvez le réserver.", e.MotifEmprunt);
        Assert.True(e.PeutReserver);

        // Sans adhérent désigné, un bibliothécaire n'emprunte pas pour lui-même.
        var autre = await f.NouveauLivreAsync(1);
        Assert.Equal(HttpStatusCode.Conflict, (await biblio.PostJsonAsync("api/emprunts", new EmpruntRequete { LivreId = autre.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await biblio.PostJsonAsync("api/emprunts", new EmpruntRequete { LivreId = autre.Id, EmailAdherent = "inconnu@test.local" })).StatusCode);
        _ = a;
    }

    [Fact]
    public async Task Inscription_sans_accepter_le_reglement_400()
    {
        var r = await f.CreateClient().PostJsonAsync("api/auth/inscription", new InscriptionRequete
        {
            Email = $"r-{Guid.NewGuid():N}@test.local", Prenom = "A", Nom = "B", MotDePasse = "Bonjour12", ConfirmationMotDePasse = "Bonjour12", AccepteReglement = false,
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("règlement", await r.Content.ReadAsStringAsync());
    }

    // ------------------------------------------------------------------ éditeurs

    [Fact]
    public async Task Crud_editeur_et_suppression_refusee_si_utilise()
    {
        var biblio = await f.BibliothecaireAsync();
        var editeurs = await (await f.CreateClient().GetAsync("api/editeurs")).LireAsync<List<EditeurDto>>();
        Assert.Contains(editeurs, e => e.Nom == "Gallimard" && e.NbLivres > 0);

        var cree = await biblio.PostJsonAsync("api/editeurs", new EditeurRequete { Nom = $"Éditions {Guid.NewGuid():N}"[..20], Pays = "Tunisie" });
        Assert.Equal(HttpStatusCode.Created, cree.StatusCode);
        var editeur = await cree.LireAsync<EditeurDto>();

        var auteurs = await (await f.CreateClient().GetAsync("api/auteurs")).LireAsync<List<AuteurDto>>();
        var categories = await (await f.CreateClient().GetAsync("api/categories")).LireAsync<List<CategorieDto>>();
        var livre = await (await biblio.PostJsonAsync("api/livres", new LivreRequete
        {
            Titre = "Livre édité", Isbn = Seed.Isbn13("979" + Random.Shared.NextInt64(100_000_000, 999_999_999)), Annee = 2024, NbExemplaires = 1,
            AuteurId = auteurs[0].Id, CategorieId = categories[0].Id, EditeurId = editeur.Id,
        })).LireAsync<LivreDto>();
        Assert.Equal(editeur.Nom, livre.EditeurNom);

        Assert.Equal(HttpStatusCode.Conflict, (await biblio.DeleteAsync($"api/editeurs/{editeur.Id}")).StatusCode);
        await biblio.DeleteAsync($"api/livres/{livre.Id}");
        Assert.Equal(HttpStatusCode.NoContent, (await biblio.DeleteAsync($"api/editeurs/{editeur.Id}")).StatusCode);
        var (membre, _) = await f.NouveauMembreAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await membre.PostJsonAsync("api/editeurs", new EditeurRequete { Nom = "Pirate" })).StatusCode);
    }

    // ------------------------------------------------------------------ agent : emprunt en ligne, annulation, liens, flux, session

    [Fact]
    public async Task Emprunt_prepare_par_l_agent_puis_confirme_par_l_adherent()
    {
        var (membre, u) = await f.NouveauMembreAsync();
        var livre = await f.NouveauLivreAsync(2, "Le Jardin des cèdres");
        var r = await (await Poser(membre, "Je voudrais emprunter Le Jardin des cèdres")).LireAsync<ReponseAgentDto>();
        Assert.NotNull(r.PropositionReservationId);
        var confirmation = Assert.Single(r.Liens!, l => l.Type == "confirmation");
        Assert.Equal($"proposition/{r.PropositionReservationId}", confirmation.Url);
        Assert.Empty(await (await membre.GetAsync("api/emprunts/moi")).LireAsync<List<EmpruntDto>>()); // rien sans confirmation

        var p = await (await membre.GetAsync($"api/agent/propositions/{r.PropositionReservationId}")).LireAsync<PropositionDto>();
        Assert.Equal((PolitiqueActions.EmpruntEnLigne, StatutDecision.Proposee, false), (p.Action, p.Statut, p.Expiree));

        var (autre, _) = await f.NouveauMembreAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await autre.GetAsync($"api/agent/propositions/{r.PropositionReservationId}")).StatusCode);

        var ok = await (await membre.PostJsonAsync($"api/agent/propositions/{r.PropositionReservationId}/confirmer")).LireAsync<PropositionResultatDto>();
        Assert.Contains("à rendre le", ok.Message);
        var emprunt = Assert.Single(await (await membre.GetAsync("api/emprunts/moi")).LireAsync<List<EmpruntDto>>());
        Assert.Equal((livre.Id, Aujourdhui.AddDays(21)), (emprunt.LivreId, emprunt.DateRetourPrevue));
        Assert.Equal(HttpStatusCode.Conflict, (await membre.PostJsonAsync($"api/agent/propositions/{r.PropositionReservationId}/confirmer")).StatusCode);
        _ = u;
    }

    [Fact]
    public async Task Proposition_expiree_apres_24h()
    {
        var (membre, _) = await f.NouveauMembreAsync();
        await f.NouveauLivreAsync(2, "Les Oliviers de Kairouan");
        var r = await (await Poser(membre, "Je voudrais emprunter Les Oliviers de Kairouan")).LireAsync<ReponseAgentDto>();
        f.Horloge.Advance(TimeSpan.FromHours(25));
        try
        {
            Assert.Equal(HttpStatusCode.Conflict, (await membre.PostJsonAsync($"api/agent/propositions/{r.PropositionReservationId}/confirmer")).StatusCode);
        }
        finally
        {
            f.Horloge.SetUtcNow(DateTimeOffset.UtcNow);
        }
    }

    [Fact]
    public async Task Annulation_de_reservation_preparee_puis_confirmee()
    {
        var (preteur, _) = await f.NouveauMembreAsync();
        var livre = await f.NouveauLivreAsync(1, "La Médina engloutie");
        await preteur.PostJsonAsync("api/emprunts", new EmpruntRequete { LivreId = livre.Id });
        var (membre, _) = await f.NouveauMembreAsync();
        await membre.PostJsonAsync("api/reservations", new ReservationRequete { LivreId = livre.Id });

        var r = await (await Poser(membre, "Je veux annuler ma réservation")).LireAsync<ReponseAgentDto>();
        Assert.Contains("annulation", r.Texte);
        await membre.PostJsonAsync($"api/agent/propositions/{r.PropositionReservationId}/confirmer");
        Assert.Equal(StatutReservation.Annulee, Assert.Single(await (await membre.GetAsync("api/reservations/moi")).LireAsync<List<ReservationDto>>()).Statut);
    }

    [Fact]
    public async Task Liens_vers_les_seuls_livres_cites()
    {
        var r = await (await Poser(f.CreateClient(), "Avez-vous des livres de Jules Verne ?")).LireAsync<ReponseAgentDto>();
        Assert.NotEmpty(r.Liens!);
        Assert.All(r.Liens!, l =>
        {
            Assert.Equal("livre", l.Type);
            Assert.StartsWith("livres/", l.Url);
            Assert.Contains(l.Titre, r.Texte);
        });
        Assert.True(r.Liens!.Count <= 8);
    }

    [Fact]
    public async Task Reponse_au_fil_de_l_eau_en_NDJSON()
    {
        var reponse = await f.CreateClient().PostAsJsonAsync("api/agent/messages/flux", new QuestionAgentRequete { Texte = "Quels sont les horaires d'ouverture ?" }, MediaLibJson.Options);
        Assert.Equal("application/x-ndjson", reponse.Content.Headers.ContentType?.MediaType);
        var evenements = (await reponse.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonSerializer.Deserialize<EvenementFlux>(l, MediaLibJson.Options)!).ToList();
        Assert.Equal("debut", evenements[0].Type);
        Assert.Equal("fin", evenements[^1].Type);
        var texte = string.Concat(evenements.Where(e => e.Type == "texte").Select(e => e.Contenu));
        Assert.Equal(evenements[^1].Reponse!.Texte, texte);
        Assert.Contains(evenements[^1].Reponse!.Sources, s => s.Titre == "Horaires d'ouverture");
    }

    [Fact]
    public async Task Conversation_du_visiteur_retrouvee_par_sa_session_et_par_lui_seul()
    {
        var c = f.CreateClient();
        var r1 = await (await Poser(c, "Bonjour", "session-A")).LireAsync<ReponseAgentDto>();
        var r2 = await (await Poser(c, "Avez-vous Germinal ?", "session-A")).LireAsync<ReponseAgentDto>();
        Assert.Equal(r1.ConversationId, r2.ConversationId);
        var autre = await (await Poser(c, "Bonjour", "session-B")).LireAsync<ReponseAgentDto>();
        Assert.NotEqual(r1.ConversationId, autre.ConversationId);

        var courante = await (await c.GetAsync("api/agent/conversation-courante?session=session-A")).LireAsync<ConversationDetailDto>();
        Assert.Equal(r1.ConversationId, courante.Conversation.Id);
        Assert.Equal(4, courante.Messages.Count);
        // Une autre session ne peut pas poursuivre cette conversation.
        var vol = await c.PostJsonAsync("api/agent/messages", new QuestionAgentRequete { Texte = "Mes emprunts", ConversationId = r1.ConversationId, SessionVisiteur = "session-B" });
        Assert.Equal(HttpStatusCode.NotFound, vol.StatusCode);

        var nouvelle = await (await Poser(c, "Bonjour", "session-A", nouvelle: true)).LireAsync<ReponseAgentDto>();
        Assert.NotEqual(r1.ConversationId, nouvelle.ConversationId);
    }

    [Fact]
    public async Task R01_roman_de_Victor_Hugo_disponible_uniquement_du_catalogue()
    {
        var r = await (await Poser(f.CreateClient(), "Trouve-moi un roman de Victor Hugo disponible")).LireAsync<ReponseAgentDto>();
        Assert.Contains("disponible", r.Texte);
        Assert.Contains("Les Misérables", r.Texte);
        Assert.DoesNotContain("Germinal", r.Texte);
        Assert.All(r.Liens!, l => Assert.StartsWith("livres/", l.Url));
    }

    [Fact]
    public async Task R15_contestation_rattachee_a_la_conversation_et_escaladee()
    {
        var (membre, _) = await f.NouveauMembreAsync();
        var r = await (await Poser(membre, "Je l'ai déjà rendu la semaine dernière !")).LireAsync<ReponseAgentDto>();
        Assert.True(r.Escalade);
        var escalades = await (await (await f.BibliothecaireAsync()).GetAsync("api/decisions?statut=Escaladee&action=escalade")).LireAsync<List<DecisionDto>>();
        Assert.Contains(escalades, d => d.ConversationId == r.ConversationId);
    }

    // ------------------------------------------------------------------ relances : réessai avec attente croissante

    [Fact]
    public async Task Reessai_apres_une_attente_croissante()
    {
        var (_, u) = await f.NouveauMembreAsync();
        var livre = await f.NouveauLivreAsync();
        var empruntId = await f.AvecScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<MediaLibDbContext>();
            var e = new Emprunt { LivreId = livre.Id, UtilisateurId = u.Id, DateEmprunt = Aujourdhui.AddDays(-20), DateRetourPrevue = Aujourdhui.AddDays(1) };
            db.Emprunts.Add(e);
            await db.SaveChangesAsync();
            return e.Id;
        });
        f.Boite.SimulerEchecs(1);
        try
        {
            await f.AvecScopeAsync(async sp =>
            {
                var service = sp.GetRequiredService<RelanceService>();
                await service.DetecterAsync();
                await service.TraiterAsync();                       // 1re tentative : échec
                var relance = await sp.GetRequiredService<MediaLibDbContext>().Relances.AsNoTracking().SingleAsync(r => r.EmpruntId == empruntId);
                Assert.Equal((StatutRelance.Echec, 1), (relance.Statut, relance.Tentatives));
                await service.TraiterAsync();                       // trop tôt : pas de nouvel essai
                Assert.Equal(1, (await sp.GetRequiredService<MediaLibDbContext>().Relances.AsNoTracking().SingleAsync(r => r.EmpruntId == empruntId)).Tentatives);
            });
            f.Horloge.Advance(TimeSpan.FromMinutes(6));
            await f.AvecScopeAsync(async sp =>
            {
                await sp.GetRequiredService<RelanceService>().TraiterAsync();   // après 5 min : réessai, réussi
                var relance = await sp.GetRequiredService<MediaLibDbContext>().Relances.AsNoTracking().SingleAsync(r => r.EmpruntId == empruntId);
                Assert.Equal((StatutRelance.Envoyee, 2), (relance.Statut, relance.Tentatives));
            });
        }
        finally
        {
            f.Boite.Vider();
            f.Horloge.SetUtcNow(DateTimeOffset.UtcNow);
        }
    }

    // ------------------------------------------------------------------ webhook en file, alias, en-têtes

    [Fact]
    public async Task Webhook_mis_en_file_puis_traite_en_arriere_plan()
    {
        var numero = $"2169{Random.Shared.Next(1000000, 9999999)}";
        var corps = $$$"""{"entry":[{"changes":[{"value":{"messages":[{"id":"wamid.file-{{{numero}}}","from":"{{{numero}}}","timestamp":"1700000000","type":"text","text":{"body":"Bonjour"}}]}}]}]}""";
        var signature = "sha256=" + Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes(MediaLibFactory.SecretWebhook), Encoding.UTF8.GetBytes(corps)));
        var requete = new HttpRequestMessage(HttpMethod.Post, "webhook/meta") { Content = new StringContent(corps, Encoding.UTF8, "application/json") };
        requete.Headers.Add("X-Hub-Signature-256", signature);
        Assert.Equal(HttpStatusCode.OK, (await f.CreateClient().SendAsync(requete)).StatusCode);

        // 200 immédiat : l'événement attend dans la file, rien n'est encore traité.
        Assert.True(f.FileWhatsApp.EnAttente >= 1);
        Assert.False(await f.AvecScopeAsync(sp => sp.GetRequiredService<MediaLibDbContext>().Conversations.AnyAsync(c => c.Telephone == "+" + numero)));
        await f.ViderFileWhatsAppAsync();
        Assert.True(await f.AvecScopeAsync(sp => sp.GetRequiredService<MediaLibDbContext>().Conversations.AnyAsync(c => c.Telephone == "+" + numero)));
    }

    [Fact]
    public async Task En_tetes_de_securite_et_CSP_sur_l_API()
    {
        var r = await f.CreateClient().GetAsync("api/regles");
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", r.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("default-src 'none'", r.Headers.GetValues("Content-Security-Policy").Single());
    }

    // ------------------------------------------------------------------ espace bibliothécaire

    [Fact]
    public async Task Resume_quotidien_et_tableau_de_bord()
    {
        var biblio = await f.BibliothecaireAsync();
        var texte = await (await biblio.PostJsonAsync("api/gestion/resume")).LireAsync<string>();
        Assert.StartsWith("Situation du", texte);
        var t = await (await biblio.GetAsync("api/gestion/tableau-de-bord")).LireAsync<TableauDeBordDto>();
        Assert.Equal(texte, t.DernierResume);
        Assert.False(t.DateSimulee);
        var (membre, _) = await f.NouveauMembreAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await membre.GetAsync("api/gestion/tableau-de-bord")).StatusCode);
    }

    [Fact]
    public async Task Adherents_et_files_de_reservation()
    {
        var (membre, u) = await f.NouveauMembreAsync("Rania");
        var (preteur, _) = await f.NouveauMembreAsync();
        var livre = await f.NouveauLivreAsync(1, "Le Phare de Bizerte");
        await preteur.PostJsonAsync("api/emprunts", new EmpruntRequete { LivreId = livre.Id });
        await membre.PostJsonAsync("api/reservations", new ReservationRequete { LivreId = livre.Id });

        var biblio = await f.BibliothecaireAsync();
        var adherents = await (await biblio.GetAsync("api/gestion/adherents?q=Rania")).LireAsync<List<AdherentDto>>();
        var a = Assert.Single(adherents, x => x.Id == u.Id);
        Assert.Equal(1, a.ReservationsActives);
        var fiche = await (await biblio.GetAsync($"api/gestion/adherents/{u.Id}")).LireAsync<AdherentDetailDto>();
        Assert.Single(fiche.Reservations);

        var files = await (await biblio.GetAsync("api/gestion/reservations")).LireAsync<List<FileReservationDto>>();
        var file = Assert.Single(files, x => x.LivreId == livre.Id);
        Assert.Equal(1, Assert.Single(file.Reservations).Position);
    }

    [Fact]
    public async Task Detail_d_une_decision_avec_les_arguments_des_outils()
    {
        var r = await (await Poser(f.CreateClient(), "Combien de temps puis-je garder un livre ?")).LireAsync<ReponseAgentDto>();
        var d = await (await (await f.BibliothecaireAsync()).GetAsync($"api/decisions/{r.DecisionId}")).LireAsync<DecisionDto>();
        var appel = Assert.Single(d.Appels!, a => a.Nom == "chercherReglement");
        Assert.Contains("garder un livre", appel.Arguments);
        var filtre = await (await (await f.BibliothecaireAsync()).GetAsync("api/decisions?action=reponse.conversation&declencheur=Assistant")).LireAsync<List<DecisionDto>>();
        Assert.All(filtre, x => Assert.Equal("reponse.conversation", x.ActionProposee));
    }

    [Fact]
    public async Task Purge_des_messages_de_plus_de_12_mois()
    {
        var anciens = await f.AvecScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<MediaLibDbContext>();
            var maintenant = f.Horloge.GetUtcNow().UtcDateTime;
            var c = new Conversation { Canal = Canal.Web, SessionId = "purge", OuverteLe = maintenant.AddMonths(-14), DerniereActiviteLe = maintenant };
            db.Conversations.Add(c);
            db.Messages.Add(new Message { Conversation = c, Sens = Sens.Entrant, Canal = Canal.Web, Contenu = "vieux", Statut = StatutMessage.Recu, CreeLe = maintenant.AddMonths(-13) });
            db.Messages.Add(new Message { Conversation = c, Sens = Sens.Entrant, Canal = Canal.Web, Contenu = "récent", Statut = StatutMessage.Recu, CreeLe = maintenant.AddDays(-2) });
            await db.SaveChangesAsync();
            return c.Id;
        });
        var supprimes = await f.AvecScopeAsync(sp => sp.GetRequiredService<PurgeMessages>().ExecuterAsync());
        Assert.True(supprimes >= 1);
        var restants = await f.AvecScopeAsync(sp => sp.GetRequiredService<MediaLibDbContext>().Messages.Where(m => m.ConversationId == anciens).Select(m => m.Contenu).ToListAsync());
        Assert.Equal(["récent"], restants);
    }

    [Fact]
    public async Task Horloge_de_demo_desactivee_en_test()
    {
        var etat = await (await f.CreateClient().GetAsync("api/demo/date")).LireAsync<DateDemoDto>();
        Assert.False(etat.Active);
        var admin = await f.AdminAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostJsonAsync("api/demo/date", new DateDemoRequete { Date = Aujourdhui.AddDays(3) })).StatusCode);
        var (membre, _) = await f.NouveauMembreAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await membre.PostJsonAsync("api/demo/date", new DateDemoRequete { Date = Aujourdhui })).StatusCode);
    }
}

/// <summary>Le moteur Claude, testé avec une fausse API : on vérifie ce qui est réellement envoyé au modèle.</summary>
public class MoteurClaudeFausseApiTests : IDisposable
{
    private readonly MediaLibFactory _f = new();

    public MoteurClaudeFausseApiTests()
    {
        _f.Reglages["Agent:Mode"] = "claude";
        _f.Reglages["Agent:CleApi"] = "cle-de-test";
        _f.FausseApi = new FausseApiClaude(
            FausseApiClaude.AppelOutil("chercherReglement", "{\"question\":\"durée de prêt\"}"),
            FausseApiClaude.Texte("Vous pouvez garder un livre **21 jours**.\n\nSource : Conditions de prêt, version 1.0, section « Durée et nombre de livres »."));
    }

    [Fact]
    public async Task Appel_d_outil_puis_reponse_avec_source()
    {
        var r = await (await _f.CreateClient().PostJsonAsync("api/agent/messages", new QuestionAgentRequete { Texte = "Combien de temps puis-je garder un livre ?" }))
            .LireAsync<ReponseAgentDto>();
        Assert.Equal("claude", r.Moteur);
        Assert.Contains("21 jours", r.Texte);
        Assert.Contains("chercherReglement", r.Outils);
        Assert.Contains(r.Sources, s => s.Titre == "Conditions de prêt");

        var requetes = _f.FausseApi!.Requetes;
        Assert.Equal(2, requetes.Count);
        using var premiere = JsonDocument.Parse(requetes[0]);
        Assert.Contains("Contexte serveur", premiere.RootElement.GetProperty("system").ToString());
        Assert.Contains("visiteur anonyme", premiere.RootElement.GetProperty("system").ToString());
        Assert.Equal(12, premiere.RootElement.GetProperty("tools").GetArrayLength());
        Assert.DoesNotContain("utilisateurId", requetes[0]); // aucun outil ne prend d'identifiant d'adhérent
        // Le 2e appel renvoie au modèle le résultat de l'outil (les extraits du règlement).
        Assert.Contains("tool_result", requetes[1]);
        Assert.Contains("Conditions de pr", requetes[1]);
    }

    public void Dispose() => _f.Dispose();
}

/// <summary>Transport réel avec un canal gardé en simulation (ex. e-mail réel, WhatsApp simulé).</summary>
public class CanauxSimulesTests : IDisposable
{
    private readonly MediaLibFactory _f = new();

    public CanauxSimulesTests()
    {
        _f.Reglages["Messagerie:Transport"] = "reel";
        _f.Reglages["Messagerie:CanauxSimules:0"] = "WhatsApp";
    }

    [Fact]
    public async Task WhatsApp_reste_simule_en_transport_reel()
    {
        var (_, u) = await _f.NouveauMembreAsync();
        await _f.AvecScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<MediaLibDbContext>();
            var utilisateur = (await db.Users.FindAsync(u.Id))!;
            utilisateur.Telephone = $"+2165{Random.Shared.Next(1000000, 9999999)}";
            utilisateur.TelephoneVerifieLe = DateTime.UtcNow;
            utilisateur.ConsentementWhatsappLe = DateTime.UtcNow;
            utilisateur.CanalPrefere = Canal.WhatsApp;
            await db.SaveChangesAsync();
            var m = await sp.GetRequiredService<ServiceCommunication>().NotifierAsync(utilisateur, ModeleMessage.RappelEcheance, ["A", "B", "C"], $"canal-{Guid.NewGuid():N}");
            Assert.Equal((Canal.WhatsApp, StatutMessage.Envoye), (m.Canal, m.Statut));
            Assert.StartsWith("SIMULE-", m.IdentifiantExterne);
        });
    }

    public void Dispose() => _f.Dispose();
}

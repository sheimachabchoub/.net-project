using MediaLib.Api.Agent;
using MediaLib.Api.Communication;
using MediaLib.Api.Controllers;
using MediaLib.Api.Infrastructure;
using MediaLib.Api.Services;
using MediaLib.Shared;

namespace MediaLib.Tests.Unitaires;

public class CalendrierTests
{
    private static readonly TimeZoneInfo Tunis = Calendrier.Fuseau("Africa/Tunis");

    [Fact]
    public void Detection_quotidienne_a_9h_heure_de_Tunis()
    {
        // 07:00 UTC = 08:00 à Tunis (UTC+1) → prochaine détection le jour même à 9 h (08:00 UTC).
        var avant = new DateTimeOffset(2026, 12, 4, 7, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero), Calendrier.ProchaineQuotidienne(avant, new TimeOnly(9, 0), Tunis).ToUniversalTime());
        // 10:00 à Tunis → le lendemain.
        var apres = new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.Zero), Calendrier.ProchaineQuotidienne(apres, new TimeOnly(9, 0), Tunis).ToUniversalTime());
    }

    [Fact]
    public void Purge_le_premier_du_mois_a_3h()
    {
        var milieu = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        var prochaine = Calendrier.ProchaineMensuelle(milieu, 1, new TimeOnly(3, 0), Tunis);
        Assert.Equal((2027, 1, 1, 3), (prochaine.Year, prochaine.Month, prochaine.Day, prochaine.Hour));
    }
}

public class TexteRicheTests
{
    [Fact]
    public void Echappe_puis_convertit_gras_et_italique()
    {
        Assert.Equal("Un &lt;b&gt;piège&lt;/b&gt;", TexteRiche.EnHtml("Un <b>piège</b>"));
        Assert.Equal("<strong>21 jours</strong> et <em>une</em> prolongation", TexteRiche.EnHtml("**21 jours** et *une* prolongation"));
        Assert.Equal("5 * 3 = 15", TexteRiche.EnHtml("5 * 3 = 15"));
    }
}

public class LiensCitesTests
{
    private static JournalOutils Journal()
    {
        var j = new JournalOutils();
        j.Livres([(1, "L'Étranger"), (2, "La Peste"), (3, "Germinal")]);
        return j;
    }

    [Fact]
    public void Seulement_les_livres_cites_avec_apostrophes_typographiques()
    {
        var liens = Journal().Liens("Je vous conseille « L’Étranger » de Camus.");
        Assert.Equal("livres/1", Assert.Single(liens).Url);
    }

    [Fact]
    public void Aucun_titre_cite_tous_les_livres_trouves_et_confirmations_gardees()
    {
        var j = Journal();
        j.Proposition(42, "Confirmer l'emprunt");
        var liens = j.Liens("Voici ce que j'ai trouvé.");
        Assert.Equal("proposition/42", liens[0].Url);
        Assert.Equal(4, liens.Count);
    }

    [Fact]
    public void Huit_liens_au_maximum()
    {
        var j = new JournalOutils();
        j.Livres(Enumerable.Range(1, 12).Select(i => (i, $"Livre {i}")));
        Assert.Equal(8, j.Liens("rien de cité").Count);
    }
}

public class HorlogeDemoTests
{
    [Fact]
    public void Decaler_puis_revenir_a_la_date_reelle()
    {
        var fichier = Path.Combine(Path.GetTempPath(), $"horloge-{Guid.NewGuid():N}.json");
        try
        {
            var horloge = new HorlogeDemo(fichier);
            Assert.False(horloge.DateSimulee);
            var cible = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10);
            horloge.DefinirDate(cible);
            var relue = new HorlogeDemo(fichier); // une autre instance (ex. l'API) relit le fichier
            Assert.Equal(cible, DateOnly.FromDateTime(relue.GetUtcNow().UtcDateTime));
            Assert.True(relue.DateSimulee);
            horloge.Reinitialiser();
            Assert.False(File.Exists(fichier));
        }
        finally
        {
            if (File.Exists(fichier)) File.Delete(fichier);
        }
    }
}

public class FluxEtModelesTests
{
    [Fact]
    public void Le_flux_redonne_exactement_le_texte()
    {
        const string texte = "La durée de prêt est de 21 jours.\nUn membre peut emprunter 5 livres au maximum.";
        var morceaux = AgentController.Decouper(texte).ToList();
        Assert.True(morceaux.Count > 2);
        Assert.Equal(texte, string.Concat(morceaux));
    }

    [Fact]
    public void Modeles_alignes_sur_le_projet_Symfony()
    {
        Assert.Equal("Bonjour Sarra, le livre « Fondation » est en retard depuis le 21/11/2026. Merci de le rapporter rapidement ou de contacter la bibliothèque.",
            ModeleMessage.RelanceRetardJ7.Texte(["Sarra", "Fondation", "21/11/2026"]));
        Assert.Contains("Envoyez STOP", ModeleMessage.LiaisonConfirmee.Texte(["Sarra"]));
    }

    [Fact]
    public void Emprunt_en_ligne_et_annulation_automatiques_comptoir_interdit()
    {
        var politique = new PolitiqueActions();
        Assert.Equal(Classement.Automatique, politique.Classer(PolitiqueActions.EmpruntEnLigne));
        Assert.Equal(Classement.Automatique, politique.Classer(PolitiqueActions.AnnulationReservation));
        Assert.Equal(Classement.Interdite, politique.Classer(PolitiqueActions.EmpruntEnregistrer));
    }
}

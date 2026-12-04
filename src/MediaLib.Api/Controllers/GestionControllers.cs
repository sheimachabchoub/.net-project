using MediaLib.Api.Data;
using MediaLib.Api.Domain;
using MediaLib.Api.Infrastructure;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediaLib.Api.Controllers;

/// <summary>Tableau de bord, adhérents et files de réservation de l'espace bibliothécaire.</summary>
[ApiController]
[Route("api/gestion")]
[Authorize(Roles = Roles.Gestion)]
[Produces("application/json")]
public class GestionController(MediaLibDbContext db, EmpruntService emprunts, ReservationService reservations, UserManager<Utilisateur> users, TimeProvider horloge) : ControllerBase
{
    /// <summary>Compteurs, dernier résumé quotidien, derniers messages et date (éventuellement simulée).</summary>
    [HttpGet("tableau-de-bord")]
    [ProducesResponseType<TableauDeBordDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<TableauDeBordDto> TableauDeBord(CancellationToken ct)
    {
        var aujourdhui = horloge.Aujourdhui();
        var limite = aujourdhui.AddDays(emprunts.Regles.JoursAvantEcheance);
        var compteurs = new CompteursDto(
            await db.Emprunts.CountAsync(e => e.DateRetourReelle == null, ct),
            await db.Emprunts.CountAsync(e => e.DateRetourReelle == null && e.DateRetourPrevue < aujourdhui, ct),
            await db.Emprunts.CountAsync(e => e.DateRetourReelle == null && e.DateRetourPrevue >= aujourdhui && e.DateRetourPrevue <= limite, ct),
            await db.Reservations.CountAsync(r => r.Statut == StatutReservation.EnAttente || r.Statut == StatutReservation.Notifiee, ct),
            await db.Decisions.CountAsync(d => d.Statut == StatutDecision.EnAttenteValidation, ct),
            await db.Conversations.CountAsync(c => c.Etat == EtatConversation.Humain, ct));
        var resume = await db.Decisions.Where(d => d.ActionProposee == PolitiqueActions.ResumeQuotidien)
            .OrderByDescending(d => d.CreeLe).FirstOrDefaultAsync(ct);
        var messages = await db.Messages.Include(m => m.Conversation).ThenInclude(c => c.Utilisateur)
            .OrderByDescending(m => m.CreeLe).ThenByDescending(m => m.Id).Take(12).ToListAsync(ct);
        var derniers = messages.Select(m => new MessageResumeDto(m.Id, m.ConversationId, m.Canal, m.Sens,
            m.Conversation.Utilisateur?.NomComplet ?? m.Conversation.Telephone ?? "Visiteur",
            m.Contenu.Length > 140 ? m.Contenu[..140] + "…" : m.Contenu, m.Statut, m.CreeLe)).ToList();
        var simulee = horloge is HorlogeDemo h && h.DateSimulee;
        return new TableauDeBordDto(compteurs, resume?.Resultat, resume?.CreeLe, derniers, horloge.Maintenant(), simulee);
    }

    /// <summary>Calcule et publie tout de suite le résumé quotidien (sinon publié chaque jour à 8 h 30).</summary>
    [HttpPost("resume")]
    [ProducesResponseType<string>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<string> Resume([FromServices] TraitementPlanifie traitement, CancellationToken ct) => await traitement.ResumeAsync(ct);

    /// <summary>Adhérents (rôle Membre), avec leurs emprunts, retards et réservations.</summary>
    [HttpGet("adherents")]
    [ProducesResponseType<List<AdherentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<List<AdherentDto>> Adherents([FromQuery] string? q, CancellationToken ct)
    {
        var membres = (await users.GetUsersInRoleAsync(Roles.Membre)).AsEnumerable();
        if (!string.IsNullOrWhiteSpace(q))
            membres = membres.Where(u => (u.Email ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || u.NomComplet.Contains(q, StringComparison.OrdinalIgnoreCase));
        var resultat = new List<AdherentDto>();
        foreach (var u in membres.OrderBy(u => u.Nom).ThenBy(u => u.Prenom).Take(300))
            resultat.Add(await AdherentAsync(u, ct));
        return resultat;
    }

    /// <summary>Fiche d'un adhérent : tous ses emprunts (en cours et rendus) et ses réservations.</summary>
    [HttpGet("adherents/{id}")]
    [ProducesResponseType<AdherentDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<AdherentDetailDto> Adherent(string id, CancellationToken ct)
    {
        var u = await users.FindByIdAsync(id) ?? throw new IntrouvableException("Adhérent introuvable.");
        var liste = await emprunts.Requete().Where(e => e.UtilisateurId == id).OrderByDescending(e => e.DateEmprunt).ToListAsync(ct);
        return new AdherentDetailDto(await AdherentAsync(u, ct), liste.Select(emprunts.Dto).ToList(), await reservations.MesReservationsAsync(id, ct));
    }

    /// <summary>Files de réservation, livre par livre (dans l'ordre d'arrivée).</summary>
    [HttpGet("reservations")]
    [ProducesResponseType<List<FileReservationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<List<FileReservationDto>> Reservations([FromQuery] bool actives = true, CancellationToken ct = default)
    {
        var q = db.Reservations.Include(r => r.Livre).Include(r => r.Utilisateur).AsQueryable();
        if (actives) q = q.Where(r => r.Statut == StatutReservation.EnAttente || r.Statut == StatutReservation.Notifiee);
        var liste = await q.OrderBy(r => r.CreeLe).ThenBy(r => r.Id).ToListAsync(ct);
        var files = new List<FileReservationDto>();
        foreach (var groupe in liste.GroupBy(r => r.Livre).OrderBy(g => g.Key.Titre))
        {
            var items = new List<ReservationAdminDto>();
            foreach (var r in groupe)
                items.Add(new ReservationAdminDto(r.Id, r.Utilisateur.NomComplet, r.Statut, r.CreeLe, r.ExpireLe, await reservations.PositionAsync(r, ct)));
            files.Add(new FileReservationDto(groupe.Key.Id, groupe.Key.Titre, groupe.Key.NbDisponibles, items));
        }
        return files;
    }

    private async Task<AdherentDto> AdherentAsync(Utilisateur u, CancellationToken ct)
    {
        var aujourdhui = horloge.Aujourdhui();
        return new AdherentDto(u.Id, u.NomComplet, u.Email ?? "", u.Telephone, u.TelephoneVerifie, u.CanalPrefere,
            await db.Emprunts.CountAsync(e => e.UtilisateurId == u.Id && e.DateRetourReelle == null, ct),
            await db.Emprunts.CountAsync(e => e.UtilisateurId == u.Id && e.DateRetourReelle == null && e.DateRetourPrevue < aujourdhui, ct),
            await db.Reservations.CountAsync(r => r.UtilisateurId == u.Id && (r.Statut == StatutReservation.EnAttente || r.Statut == StatutReservation.Notifiee), ct));
    }
}

/// <summary>Horloge de démonstration : lire la date (public, pour le bandeau), la décaler ou la remettre à l'heure (Admin).</summary>
[ApiController]
[Route("api/demo/date")]
[Produces("application/json")]
public class DemoController(TimeProvider horloge) : ControllerBase
{
    /// <summary>Date courante de l'application et indication « date simulée » (pour le bandeau jaune).</summary>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType<DateDemoDto>(StatusCodes.Status200OK)]
    public DateDemoDto Lire() => Etat();

    /// <summary>Fait comme si l'on était à cette date (démonstration des relances J-2, J+1, J+7).</summary>
    [HttpPost]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<DateDemoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public DateDemoDto Definir(DateDemoRequete requete)
    {
        Demo().DefinirDate(requete.Date);
        return Etat();
    }

    /// <summary>Revient à la date réelle.</summary>
    [HttpDelete]
    [Authorize(Roles = Roles.Admin)]
    [ProducesResponseType<DateDemoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public DateDemoDto Reinitialiser()
    {
        Demo().Reinitialiser();
        return Etat();
    }

    private HorlogeDemo Demo() =>
        horloge as HorlogeDemo ?? throw new RegleMetierException("L'horloge de démonstration est désactivée (Demo:HorlogeActive=false).");

    private DateDemoDto Etat()
    {
        var demo = horloge as HorlogeDemo;
        return new DateDemoDto(demo is not null, demo?.DateSimulee ?? false, horloge.GetUtcNow().UtcDateTime, Math.Round((demo?.Decalage ?? TimeSpan.Zero).TotalDays, 2));
    }
}

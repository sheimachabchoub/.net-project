using System.Text.Json;

namespace MediaLib.Api.Infrastructure;

/// <summary>
/// Horloge de démonstration : l'heure réelle plus un décalage stocké dans un fichier local
/// (commande <c>demo:date</c> ou page Admin). Toute la logique métier lit l'heure via TimeProvider,
/// donc décaler cette horloge fait « vivre » J-2, J+1, J+7 en direct pendant une démo.
/// </summary>
public sealed class HorlogeDemo : TimeProvider
{
    private readonly string _fichier;
    private readonly object _verrou = new();
    private TimeSpan _decalage;
    private DateTime _dernierControle = DateTime.MinValue;
    private DateTime _dateFichier = DateTime.MinValue;

    public HorlogeDemo(string fichier)
    {
        _fichier = fichier;
        Recharger(force: true);
    }

    public string Fichier => _fichier;

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Decalage;

    public override TimeZoneInfo LocalTimeZone => System.LocalTimeZone;

    public TimeSpan Decalage
    {
        get
        {
            Recharger(force: false);
            lock (_verrou) return _decalage;
        }
    }

    public bool DateSimulee => Decalage != TimeSpan.Zero;

    /// <summary>Fait comme si l'on était le <paramref name="date"/>, à l'heure actuelle.</summary>
    public void DefinirDate(DateOnly date) => Ecrire(_fichier, CalculerDecalage(date));

    public void Reinitialiser() => Ecrire(_fichier, TimeSpan.Zero);

    public static TimeSpan CalculerDecalage(DateOnly date)
    {
        var maintenant = System.GetUtcNow();
        var cible = new DateTimeOffset(date.ToDateTime(TimeOnly.FromDateTime(maintenant.UtcDateTime)), TimeSpan.Zero);
        return cible - maintenant;
    }

    public static void Ecrire(string fichier, TimeSpan decalage)
    {
        if (decalage == TimeSpan.Zero)
        {
            if (File.Exists(fichier)) File.Delete(fichier);
            return;
        }
        File.WriteAllText(fichier, JsonSerializer.Serialize(new { decalageSecondes = (long)decalage.TotalSeconds }));
    }

    public static TimeSpan Lire(string fichier)
    {
        if (!File.Exists(fichier)) return TimeSpan.Zero;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(fichier));
            return TimeSpan.FromSeconds(doc.RootElement.GetProperty("decalageSecondes").GetInt64());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or IOException or InvalidOperationException)
        {
            return TimeSpan.Zero;
        }
    }

    // Le fichier peut être modifié par la commande demo:date pendant que l'API tourne : on le relit au plus une fois par seconde.
    private void Recharger(bool force)
    {
        var maintenant = DateTime.UtcNow;
        lock (_verrou)
        {
            if (!force && maintenant - _dernierControle < TimeSpan.FromSeconds(1)) return;
            _dernierControle = maintenant;
            var date = File.Exists(_fichier) ? File.GetLastWriteTimeUtc(_fichier) : DateTime.MinValue;
            if (!force && date == _dateFichier) return;
            _dateFichier = date;
            _decalage = Lire(_fichier);
        }
    }
}

/// <summary>
/// Horloge de l'authentification (JWT, refresh token). Elle reste sur l'heure réelle même quand la date de démo
/// est décalée, sinon les jetons seraient « pas encore valides » ou expirés pour le validateur.
/// </summary>
public sealed class HorlogeAuthentification(TimeProvider horloge)
{
    public DateTime Maintenant() => horloge.GetUtcNow().UtcDateTime;
}

# Historique des versions — MediaLib

Les règles du professeur restent prioritaires dans toutes les versions : 5 emprunts au maximum, prêt de 21 jours,
prolongation de 7 jours, `NbDisponibles` stocké, un seul auteur par livre, rôles Membre / Bibliothécaire / Admin,
API JWT avec les endpoints imposés.

## [2.0.0] — 4 décembre 2026 · « MediaLib version 2 »

Portage de **toutes** les fonctionnalités du projet Symfony d'origine.

### Ajouté
- **Horloge de démonstration** : la date de l'application peut être décalée (commande `demo:date`, ou page Admin
  *Horloge de démo*). Un bandeau jaune s'affiche sur toutes les pages. L'authentification (JWT, refresh token) garde l'heure réelle.
- **Planificateur à heures fixes** (fuseau Africa/Tunis) :
  - détection des échéances à 9 h, résumé quotidien à 8 h 30 ;
  - envoi des relances toutes les 5 min, avec une **attente croissante** entre les essais (5, 15, 45 min) ;
  - expiration des réservations toutes les heures ;
  - purge des messages de plus de 12 mois, le 1er du mois à 3 h.
- **Commandes de démonstration** : `demo:date`, `demo:relances`, `demo:resume`, `demo:whatsapp`, `demo:statut`,
  `agent:diagnostic`.
- **Emprunt en ligne** :
  - motif du refus affiché sous le bouton grisé : déjà en prêt, **livre en retard**, quota de 5, aucun exemplaire ;
  - prêt au comptoir en désignant l'adhérent par son e-mail.
- **Agent IA** :
  - 12 outils (`preparerEmprunt` et `preparerAnnulationReservation` en plus) ;
  - propositions confirmées par l'adhérent sur la page `/proposition/{id}` (valable 24 h) ;
  - réponse **au fil de l'eau** (NDJSON) ;
  - boutons vers **les seuls livres cités** (8 au maximum), gras et italique ;
  - conversation d'un visiteur retrouvée par sa session, par lui seul ;
  - bouton « Nouvelle conversation ».
- **WhatsApp** :
  - webhook mis en **file asynchrone** (réponse 200 immédiate), alias `/webhook/meta` ;
  - canaux gardés en simulation en transport réel (`Messagerie:CanauxSimules`) ;
  - textes des modèles alignés sur ceux de Meta.
- **Espace bibliothécaire** : tableau de bord (compteurs, résumé quotidien, derniers messages), adhérents (liste et fiche),
  files de réservation, détail d'une décision (outils appelés et leurs arguments), filtres du journal des décisions.
- **Éditeurs** (facultatifs sur un livre), avec CRUD et refus de suppression s'ils sont utilisés (409).
- **Inscription** : acceptation du règlement obligatoire, puis arrivée sur « Mes emprunts ».
- **Sécurité** : en-têtes de sécurité et **CSP** sur l'API et sur Blazor.
- **Accueil** : étagère de dos de livres qui sortent au survol ou au clavier.
- **Tests** : 129 tests, dont une **fausse API du modèle** pour tester le moteur Claude sans l'appeler réellement.
- **Documentation** : `docs/TRACABILITE.md` (règle → code → test), README et guide de soutenance mis à jour.
- Nouveau compte de démonstration `lecteur@medialib.local`, un membre sans retard.

### Modifié
- `Agent:MessagesParMinute` devient `Agent:MessagesParFenetre` (20) et `Agent:FenetreMinutes` (10) ; plafond quotidien par défaut : 500.
- `Planificateur:IntervalleMinutes` est remplacé par des heures fixes (`HeureDetection`, `HeureResume`…).
- La confirmation d'une proposition (`POST /api/agent/propositions/{id}/confirmer`) renvoie un `PropositionResultatDto`.
- Un bibliothécaire qui emprunte doit désigner l'adhérent (prêt au comptoir) ; sinon, l'API répond 409.

### Base de données
- Migration `PortageSymfony` : table `Editeurs`, colonnes `Livres.EditeurId`, `Conversations.SessionId`,
  `Decisions.AppelsJson`. Elle s'applique toute seule au démarrage de l'API.

## [1.0.0] — 25 novembre 2026 · « MediaLib »

Première version : solution .NET 10 en 3 projets (Api, Shared, Web) et un projet de tests.
- Catalogue (recherche, filtre, tri, pagination, CRUD), emprunts, retours, retards, réservations, prolongations.
- ASP.NET Core Identity, JWT et refresh token révocable, limitation de débit, OpenAPI avec Scalar.
- Agent IA (moteur simulé et moteur Claude), RAG BM25 avec citation des sources.
- E-mail, WhatsApp (webhook signé, liaison du numéro, STOP, fenêtre de 24 h), relances J-2 / J+1 / J+7.
- Politique des actions, journal et validation des décisions.
- Interface Blazor « Bibliothèque Vivante ».
- 97 tests, README et guide de soutenance.

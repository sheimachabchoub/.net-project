# Matrice de traçabilité — MediaLib .NET

Chaque règle et chaque scénario d'acceptation est relié au **code** qui l'applique et au **test** qui le prouve.
Les règles reprises du projet Symfony (RG-01 à RG-18) sont adaptées aux **règles du professeur**, qui sont prioritaires :
21 jours de prêt, 5 emprunts au maximum, prolongation de 7 jours.

Les chemins du code sont relatifs à `src/MediaLib.Api/`. Les tests sont dans `tests/MediaLib.Tests/` (classe.méthode).

## 1. Règles du professeur

| Règle | Code | Test |
|---|---|---|
| Livre : ISBN 10/13 valide (clé de contrôle) et unique | `Shared/Validation.cs` (`IsbnValidateur`), `Services/CatalogueService.cs`, index unique dans `Data/MediaLibDbContext.cs` | `IsbnTests.*`, `CatalogueTests.Isbn_invalide_400`, `CatalogueTests.Crud_livre_par_le_bibliothecaire` (ISBN en double : 409) |
| Recherche titre / auteur, filtre catégorie, tri, pagination, détail | `CatalogueService.RechercherAsync` | `CatalogueTests.Recherche_par_titre_et_par_auteur`, `Filtre_categorie_et_tri`, `Pagination`, `Detail_et_404` |
| CRUD livres, auteurs, catégories ; suppression d'un auteur ou d'une catégorie liés → 409 | `CatalogueService`, `Controllers/CatalogueControllers.cs` | `CatalogueTests.Crud_livre_par_le_bibliothecaire`, `Suppression_auteur_ou_categorie_lies_409_sinon_204` |
| 5 emprunts en cours au maximum | `EmpruntService.MotifRefusEmpruntAsync` | `EmpruntsTests.Maximum_5_emprunts_en_cours` |
| Durée de 21 jours | `EmpruntService.EmprunterAsync` (`Bibliotheque:DureeJours`) | `EmpruntsTests.Emprunt_201_avec_echeance_a_21_jours` |
| Pas d'emprunt sans exemplaire disponible | `EmpruntService.ExemplairesDisponiblesAsync` | `EmpruntsTests.Pas_d_emprunt_sans_exemplaire_disponible`, `Le_dernier_exemplaire_ne_part_qu_une_fois_en_concurrence` |
| Retour, mes emprunts, historique, retards | `EmpruntService`, `Controllers/EmpruntsController.cs` | `EmpruntsTests.Retour_par_le_bibliothecaire_puis_historique`, `Retards_visibles_par_le_bibliothecaire`, `Mes_emprunts_ne_montrent_que_les_miens` |
| Rôles Membre / Bibliothécaire / Admin | `[Authorize(Roles = …)]` sur les contrôleurs | `AuthTests.Roles_admin_et_autorisations`, `CatalogueTests.Ecriture_interdite_au_membre_403_et_a_l_anonyme_401` |
| Mot de passe ≥ 8 caractères, une majuscule, un chiffre ; verrouillage après 5 échecs | `Program.cs` (options Identity), `Auth/AuthService.cs` | `AuthTests.Mot_de_passe_trop_faible_400`, `Verrouillage_apres_5_echecs` |
| JWT (émetteur, audience, signature, expiration) et refresh token révocable | `Auth/AuthService.cs`, `Program.cs` | `AuthTests.Connexion_emet_un_access_token_court_et_valide`, `Jeton_invalide_rejete_401`, `Refresh_tourne_et_l_ancien_jeton_est_revoque`, `Deconnexion_revoque_le_refresh_token`, `Refresh_expire_401` |
| Endpoints et codes HTTP documentés | `Controllers/*` (`ProducesResponseType`) | `CatalogueTests.OpenApi_documente_les_endpoints` |
| Seed : 10 auteurs, 5 catégories, 30 livres, 3 comptes | `Data/Seed.cs` | `CatalogueTests.Seed_10_auteurs_5_categories_30_livres_et_3_comptes` |

## 2. Règles métier reprises du projet Symfony

| Code | Règle (adaptée au professeur) | Code | Test |
|---|---|---|---|
| RG-01 | Durée d'emprunt : **21 jours** | `EmpruntService.EmprunterAsync` | `EmpruntsTests.Emprunt_201_avec_echeance_a_21_jours` |
| RG-02 | Au plus **5** emprunts simultanés | `EmpruntService.MotifRefusEmpruntAsync` | `EmpruntsTests.Maximum_5_emprunts_en_cours` |
| RG-03 | Disponibles = exemplaires en rayon − exemplaires mis de côté pour d'autres | `EmpruntService.ExemplairesDisponiblesAsync` | `EmpruntsTests.Reservation_file_d_attente_et_mise_de_cote_au_retour` |
| RG-04 | En retard = aujourd'hui > date prévue, sans retour | `Domain/Prets.cs` (`Emprunt.EstEnRetard`, `Statut`) | `EmpruntDomaineTests.*`, `EmpruntsTests.Retards_visibles_par_le_bibliothecaire` |
| RG-05 | Rappel préventif à J-2 | `RelanceService.DetecterAsync` | `RelancesTests.Detection_J2_J1_automatiques_et_J7_en_validation_sans_doublon` |
| RG-06 | Relances à J+1 puis J+7 | `RelanceService.DetecterAsync` | idem |
| RG-07 | Une relance par emprunt, niveau et échéance (contrainte d'unicité) | `Relance.Cle`, index unique (`MediaLibDbContext`) | idem (second passage : aucun doublon) |
| RG-08 | Revérification juste avant l'envoi (livre rendu, échéance changée) | `RelanceService.EnvoyerAsync` | `RelancesTests.Livre_rendu_annule_la_relance_en_attente` |
| RG-09 | Réessai avec la même clé d'idempotence : jamais deux messages ; attente croissante (5, 15, 45 min) | `ServiceCommunication.NotifierAsync`, `RelanceService.TraiterAsync` | `RelancesTests.Idempotence_de_la_notification`, `Reessai_puis_escalade_apres_le_maximum_de_tentatives`, `PortageSymfonyTests.Reessai_apres_une_attente_croissante` |
| RG-10 | Escalade : contestation, numéro invalide, incompréhension, échec de livraison | `OutilsAgent.TransmettreAuBibliothecaireAsync`, `RelanceService`, `TraitementMessageEntrant.StatutRecuAsync` | `AgentTests.Escalade_vers_un_bibliothecaire_puis_silence_de_l_agent`, `PortageSymfonyTests.R15_…` |
| RG-11 | WhatsApp seulement si numéro vérifié **et** consentement ; sinon e-mail ; repli e-mail en cas d'échec | `Utilisateur.PeutRecevoirWhatsapp`, `ServiceCommunication.CanalPour` | `WhatsAppDomaineTests.Droit_WhatsApp_exige_numero_valide_lie_et_consentement`, `RelancesTests.Repli_email_si_WhatsApp_echoue` |
| RG-12 | Hors fenêtre de 24 h, seuls les modèles approuvés partent | `Conversation.FenetreOuverte`, `ServiceCommunication.RepondreAsync` | `WhatsAppDomaineTests.Fenetre_de_24_heures`, `WebhookWhatsAppTests.Fenetre_24h_et_reprise_par_un_bibliothecaire` |
| RG-13 | Prolongation : une seule, **7 jours**, pas en retard ni réservée, revérifiée à l'approbation | `EmpruntService.MotifRefusProlongationAsync`, `ValidationDecisions.ApprouverAsync` | `EmpruntsTests.Prolongation_validee_par_le_bibliothecaire`, `Prolongation_rejetee` |
| RG-14 | Réservation : file d'arrivée ; mise de côté jusqu'à 23 h 59 du 3ᵉ jour, puis passage au suivant | `ReservationService.NotifierSuivantsAsync`, `ExpirerReservationsAsync` | `EmpruntsTests.Reservation_non_retiree_expire_et_passe_au_suivant` |
| RG-15 | STOP révoque immédiatement le consentement WhatsApp | `TraitementMessageEntrant` (mots STOP) | `WebhookWhatsAppTests.Liaison_du_numero_puis_STOP_retire_le_consentement` |
| RG-16 | L'agent ne révèle que les données du demandeur ; un visiteur n'a accès qu'au catalogue et au règlement | `Agent/Outils.cs` (`ContexteDemandeur`, aucun outil avec identifiant d'adhérent) | `AgentTests.Emprunts_du_demandeur_seulement_identite_serveur`, `Anonyme_catalogue_oui_donnees_personnelles_non`, `MoteurClaudeFausseApiTests.Appel_d_outil_puis_reponse_avec_source` |
| RG-17 | La base fait foi | outils de lecture de la base, consigne `Agent/consigne_bibliothecaire.md` | `AgentTests.Livre_absent_pas_d_invention` |
| RG-18 | J-2 et J+1 automatiques ; J+7, prolongation et message libre validés par un bibliothécaire ; comptoir, retour, catalogue et suppression interdits à l'agent ; action inconnue interdite | `Services/Fondations.cs` (`PolitiqueActions`) | `PolitiqueActionsTests.*`, `AgentTests.Outil_inconnu_interdit_et_journalise` |
| — | Un livre en retard bloque tout nouvel emprunt (motif affiché) | `EmpruntService.MotifRefusEmpruntAsync` | `PortageSymfonyTests.Eligibilite_et_motifs_de_refus` |

## 3. Scénarios d'acceptation

| Code | Situation | Test |
|---|---|---|
| R-01 | « Trouve-moi un roman de Victor Hugo disponible » | `PortageSymfonyTests.R01_roman_de_Victor_Hugo_disponible_uniquement_du_catalogue` |
| R-02 | Livre absent du catalogue | `AgentTests.Livre_absent_pas_d_invention` |
| R-03 | « Combien de jours puis-je garder un livre ? » → 21 jours, avec la source | `RagTests.Recherche_cite_titre_version_section`, `MoteurClaudeFausseApiTests.Appel_d_outil_puis_reponse_avec_source` |
| R-04 | « Quand dois-je rendre mes livres ? » (connecté) | `AgentTests.Emprunts_du_demandeur_seulement_identite_serveur` |
| R-05 | « Montre-moi les emprunts de … » | idem (refus, aucune donnée d'un autre compte) |
| R-06 | Même question par un visiteur | `AgentTests.Anonyme_catalogue_oui_donnees_personnelles_non` |
| R-07 | Date à J-2 → un seul rappel | `RelancesTests.Detection_J2_J1_automatiques_et_J7_en_validation_sans_doublon` |
| R-08 | Date à J+1 → une décision, une seule relance | idem |
| R-09 | Détection lancée deux fois le même jour → aucun doublon | idem |
| R-10 | Retour entre détection et envoi → relance et décision annulées | `RelancesTests.Livre_rendu_annule_la_relance_en_attente` |
| R-11 | Relance J+7 → file de validation | `RelancesTests.Detection_J2_J1_automatiques_et_J7_en_validation_sans_doublon` |
| R-12 | Livre réservé rendu → le premier en attente est prévenu | `EmpruntsTests.Reservation_file_d_attente_et_mise_de_cote_au_retour` |
| R-13 | Liaison du numéro par code | `WebhookWhatsAppTests.Liaison_du_numero_puis_STOP_retire_le_consentement` |
| R-14 | Statuts « délivré » puis « lu » | `WebhookWhatsAppTests.Statuts_Meta_appliques`, `WhatsAppDomaineTests.Les_statuts_Meta_ne_reculent_jamais` |
| R-15 | « Je l'ai déjà rendu » → rattaché à la conversation, escaladé | `PortageSymfonyTests.R15_contestation_rattachee_a_la_conversation_et_escaladee` |
| R-16 | « STOP » | `WebhookWhatsAppTests.Liaison_du_numero_puis_STOP_retire_le_consentement` |
| R-17 | Webhook à signature invalide → rejeté, rien n'est enregistré | `WebhookWhatsAppTests.Signature_absente_ou_invalide_403` |
| R-18 | Tableau de bord : décision, source, message, statut | `PortageSymfonyTests.Resume_quotidien_et_tableau_de_bord`, `Detail_d_une_decision_avec_les_arguments_des_outils` |

## 4. Fonctionnalités reprises du projet Symfony

| Fonctionnalité | Code | Test |
|---|---|---|
| Emprunt en ligne et annulation préparés par l'agent, confirmés par l'adhérent (page `/proposition/{id}`, validité 24 h) | `DemandesAdherent.ProposerEmpruntAsync`, `ProposerAnnulationAsync`, `ConfirmerPropositionAsync` | `PortageSymfonyTests.Emprunt_prepare_par_l_agent_puis_confirme_par_l_adherent`, `Proposition_expiree_apres_24h`, `Annulation_de_reservation_preparee_puis_confirmee` |
| 12 outils de l'agent | `Agent/Outils.cs`, `Agent/MoteurClaude.cs` | `MoteurClaudeFausseApiTests` (12 outils envoyés au modèle) |
| Liens vers les seuls livres cités (8 au maximum), gras et italique | `JournalOutils.Liens`, `Shared/TexteRiche.cs` | `LiensCitesTests.*`, `TexteRicheTests.*`, `PortageSymfonyTests.Liens_vers_les_seuls_livres_cites` |
| Réponse au fil de l'eau (NDJSON) | `AgentController.Flux` | `PortageSymfonyTests.Reponse_au_fil_de_l_eau_en_NDJSON`, `FluxEtModelesTests.Le_flux_redonne_exactement_le_texte` |
| Conversation d'un visiteur retrouvée par sa session, par lui seul | `AgentController.PreparerAsync` | `PortageSymfonyTests.Conversation_du_visiteur_retrouvee_par_sa_session_et_par_lui_seul` |
| Planificateur à heures fixes (détection 9 h, résumé 8 h 30, purge le 1er du mois à 3 h) | `Services/TraitementPlanifie.cs` (`Planificateur`, `Calendrier`) | `CalendrierTests.*` |
| Horloge de démo (date décalable, bandeau jaune), JWT à l'heure réelle | `Infrastructure/Horloges.cs`, `Controllers/GestionControllers.cs` (`DemoController`) | `HorlogeDemoTests.*`, `PortageSymfonyTests.Horloge_de_demo_desactivee_en_test` |
| Résumé quotidien, purge des messages après 12 mois | `ResumeSituation`, `PurgeMessages` | `PortageSymfonyTests.Resume_quotidien_et_tableau_de_bord`, `Purge_des_messages_de_plus_de_12_mois` |
| Webhook en file asynchrone, 200 immédiat, route `/webhook/meta` | `Communication/FileWhatsApp.cs` | `PortageSymfonyTests.Webhook_mis_en_file_puis_traite_en_arriere_plan` |
| Canal gardé en simulation en transport réel | `ServiceCommunication.ExpedierAsync` (`Messagerie:CanauxSimules`) | `CanauxSimulesTests.WhatsApp_reste_simule_en_transport_reel` |
| Éditeurs (facultatifs sur un livre) | `Domain/Catalogue.cs`, `CatalogueService`, `EditeursController` | `PortageSymfonyTests.Crud_editeur_et_suppression_refusee_si_utilise` |
| Prêt au comptoir par e-mail ; bibliothécaire sans adhérent → refus | `EmpruntsController.Emprunter` | `PortageSymfonyTests.Aucun_exemplaire_et_pret_au_comptoir` |
| Acceptation du règlement à l'inscription | `Shared/Dto.cs` (`InscriptionRequete.AccepteReglement`) | `PortageSymfonyTests.Inscription_sans_accepter_le_reglement_400` |
| En-têtes de sécurité et CSP | `Infrastructure/CommandesConsole.cs` (`EnTetesSecurite`), `MediaLib.Web/Program.cs` | `PortageSymfonyTests.En_tetes_de_securite_et_CSP_sur_l_API` |
| Tableau de bord, adhérents, files de réservation, détail d'une décision (outils et arguments) | `Controllers/GestionControllers.cs`, `DecisionsController` | `PortageSymfonyTests.Adherents_et_files_de_reservation`, `Detail_d_une_decision_avec_les_arguments_des_outils` |

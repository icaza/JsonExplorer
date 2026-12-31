# JSON Explorer — Guide des recherches Regex

Référence pour l'onglet **Search** (mode *Regex*), le filtre de l'onglet **Table** (bouton `.*`) et les fonctions
`match()` / `search()` du mode **JSONPath**.

Tous les motifs de ce guide ont été testés avec le moteur de l'application.

---

## 1. Principe

L'application utilise les expressions régulières de **.NET** (`System.Text.RegularExpressions`), donc la syntaxe
habituelle de C# : classes `\d \w \s`, ancres `^ $ \b`, groupes, alternatives `a|b`, quantificateurs `* + ? {n,m}`,
classes Unicode `\p{L}`, options en ligne `(?i)` `(?s)` `(?m)`, etc.

### Ce qui est testé

La regex est appliquée **séparément à chaque clé et à chaque valeur** du document :

| Élément JSON | Texte réellement testé |
|---|---|
| Clé (nom de propriété) | Le nom décodé, sans guillemets |
| Chaîne | Le texte **décodé** : `\n` est un vrai saut de ligne, `\u00e9` est déjà `é`, `\"` est `"` |
| Nombre | Le texte **tel qu'écrit dans le fichier** : `12.50`, `-0`, `1e5`, `007` (si le fichier le contient) |
| Booléen | Le texte `true` ou `false` |
| `null` | Le texte `null` |
| Objet / tableau | Jamais testé lui-même (seuls ses contenus le sont) |

### Correspondance partielle

Une valeur est retenue dès que le motif apparaît **quelque part** dans le texte. Pour exiger que la valeur soit
*exactement* ce motif, ancrez-le avec `^` et `$` :

```
admin          trouve "admin", "administrator", "sysadmin"
^admin$        trouve uniquement "admin"
^admin         trouve "admin" et "administrator"
```

Comme chaque valeur est testée seule, `^` et `$` désignent le début et la fin **de la valeur** (pas du fichier).

### Casse

Insensible à la casse par défaut. La case **Match case** la rend sensible. L'option `(?i)` placée dans le motif
fonctionne aussi, mais elle est inutile dans l'onglet Search (où la casse est déjà gérée par la case).

---

## 2. Réglages de l'onglet Search

| Réglage | Effet |
|---|---|
| **Mode : Regex** | Le champ de recherche est lu comme une expression régulière |
| **Match case** | Sensible à la casse |
| **Whole word** | Entoure le motif d'une condition « mot entier » (voir le point 3 pour l'impact sur la vitesse) |
| **Search in** | *Keys and values*, *Values only* ou *Keys only* |
| **Value types** | Cochez ou décochez Strings / Numbers / Booleans / null pour limiter les valeurs testées |
| **Scope** | Par défaut tout le document. Le menu contextuel de l'arbre ou des résultats (*Search in this node*) restreint la recherche à un nœud |

Conseils de réglage :

- Pour une valeur exacte comme `^admin$`, choisissez **Values only**. Sinon une **clé** nommée `admin` serait aussi retenue.
- Pour chercher dans les noms de champs, choisissez **Keys only**.
- Pour des motifs de nombres (`^\d+$`), décochez Strings, Booleans et null : seuls les nombres sont alors testés.
- Les résultats sont limités à **100 000** lignes ; l'application l'indique si la liste est tronquée. Affinez alors le motif.

---

## 3. Moteurs et vitesse

L'application essaie d'abord le moteur **NonBacktracking** de .NET : temps de calcul proportionnel à la taille du
texte, aucun risque de motif « catastrophique », idéal pour les gros fichiers.

Ce moteur **ne gère pas** : `(?=…)` `(?!…)` `(?<=…)` `(?<!…)` (lookarounds), les références arrière (`\1`),
les groupes atomiques `(?>…)`, les groupes d'équilibrage et les conditions `(?(…)…)`.

Si votre motif en utilise, l'application bascule automatiquement sur le moteur classique (plus lent) avec une
**limite de 2 secondes par test**. Un test qui dépasse la limite est compté comme « pas de correspondance »,
sans message d'erreur.

Conséquences pratiques :

- Préférez les motifs simples sans lookaround quand le fichier est volumineux.
- Cocher **Whole word** avec une regex ajoute des lookarounds : la recherche passe donc par le moteur classique.
  Écrivez plutôt `\b…\b` dans votre motif si vous le pouvez.
- Un motif invalide affiche « Invalid regular expression: … » dans la zone d'information de l'onglet Search.

---

## 4. Exemples classés par usage

Les réglages conseillés sont notés après `→`. Sauf mention contraire, la casse est ignorée.

### 4.1 Identifiants et formats courants

```
[\w.+-]+@[\w-]+\.[\w.-]+                       E-mails                          → Values only, Strings
^[^@\s]+@[^@\s]+\.[^@\s]+$                     Valeur qui est un e-mail entier  → Values only, Strings
@gmail\.com$                                   E-mails d'un domaine précis      → Values only
^https?://                                     URLs                             → Values only
^[0-9a-f]{8}-([0-9a-f]{4}-){3}[0-9a-f]{12}$    UUID                             → Strings
^[0-9a-f]{32}$                                 Hash MD5                         → Strings
^[0-9a-f]{64}$                                 Hash SHA-256                     → Strings
^(\d{1,3}\.){3}\d{1,3}$                        Adresses IPv4                    → Strings
^#[0-9a-f]{6}$                                 Couleurs hexadécimales           → Strings
^[a-z0-9]+(?:-[a-z0-9]+)*$                     Slugs (mon-article-2024)         → Strings
^[A-Za-z0-9+/]{20,}={0,2}$                     Texte probablement en Base64     → Strings
^[A-Z]{2}\d{2}[A-Z0-9]{11,30}$                 IBAN (forme générale)            → Strings, Match case
```

### 4.2 Dates, heures et téléphones

```
^\d{4}-\d{2}-\d{2}                             Dates ISO (avec ou sans heure)   → Strings
^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}                 Dates ISO avec heure             → Strings
^2024-                                         Toutes les dates de 2024         → Strings
^(19|20)\d{2}$                                 Années de 1900 à 2099            → Strings ou Numbers
^(?:[01]\d|2[0-3]):[0-5]\d(:[0-5]\d)?$         Heures HH:MM ou HH:MM:SS         → Strings
^(\+33|0)[1-9]([ .-]?\d{2}){4}$                Téléphone français               → Strings
^\+?\d[\d\s().-]{6,}$                          Téléphone international souple   → Strings
^\d{5}$                                        Code postal français             → Strings
```

### 4.3 Nombres

À utiliser avec **Numbers** seul coché (décochez Strings, Booleans, null). Rappel : le nombre est testé tel qu'écrit.

```
^-?\d+$                                        Entiers (positifs ou négatifs)
^-?\d+\.\d+$                                   Décimaux
^\d{6,}$                                       Entiers de 6 chiffres ou plus
^\d{4,}(\.\d+)?$                               Nombres positifs de 1000 ou plus
[eE]                                           Nombres en notation scientifique (1e5)
^0\d                                           Nombres écrits avec un zéro initial (007), invalides en JSON strict
^(0|[1-9]\d*)$                                 Entiers sans zéro initial
```

Pour des comparaisons numériques réelles (`> 1000`, `< 50`), utilisez plutôt le mode JSONPath (point 7).

### 4.4 Texte libre

```
error|warn|fatal                               Un des trois mots                → Values only
\bTODO\b                                       Le mot TODO isolé                → Strings
^$                                             Chaînes vides                    → Strings, Values only
^\s|\s$                                        Espaces en début ou fin de valeur → Strings
\s{2,}                                         Espaces multiples                → Strings
\n                                             Chaînes contenant un saut de ligne → Strings
(?s)^.{100,}$                                  Chaînes de 100 caractères ou plus → Strings
^.{0,3}$                                       Chaînes très courtes (0 à 3 caractères)
[^\x00-\x7F]                                   Caractères non ASCII (accents, emojis…)
\p{L}+                                         Au moins une lettre (toutes langues)
\p{Lu}{3,}                                     Trois majuscules consécutives ou plus
^[A-Z][a-z]+( [A-Z][a-z]+)+$                   « Prénom Nom » simple              → Match case
<[^>]+>                                        Balises HTML ou XML dans une chaîne
^\s*[\{\[]                                     Chaînes qui contiennent du JSON   → Strings
```

Le point `.` ne reconnaît pas le saut de ligne. Placez `(?s)` au début du motif si vos chaînes peuvent en contenir
(c'est le cas de `(?s)^.{100,}$` ci-dessus).

### 4.5 Booléens et null

```
^true$                                         Booléens vrais                   → Booleans seul
^false$                                        Booléens faux                    → Booleans seul
^null$                                         Valeurs null                     → null seul
```

Pour ces cas, la recherche texte simple (mode *Text*) fait aussi l'affaire.

### 4.6 Recherche dans les noms de champs (Keys only)

```
password|secret|token|api[_-]?key              Champs sensibles
^(id|.+_id|.+Id)$                              Champs d'identifiant (id, user_id, userId)
^_                                             Champs commençant par un tiret bas
^(created|updated|deleted)(_at|At)$            Champs de date de cycle de vie
\d                                             Noms de champs contenant un chiffre
^[A-Z]                                         Noms commençant par une majuscule (mélange de conventions)
```

### 4.7 Motifs avec lookaround ou référence arrière (moteur classique, plus lent)

```
^(?!.*test).*$                                 Valeurs qui NE contiennent PAS « test »
^(?!draft)                                     Valeurs qui ne commencent pas par « draft »
(.)\1{3,}                                      Même caractère répété 4 fois ou plus
^(?=.*\d)(?=.*[A-Z]).{8,}$                     8 caractères ou plus avec un chiffre et une majuscule
(?<=price: )\d+                                Nombre précédé de « price: » dans un texte
```

---

## 5. Recettes (réglages complets)

| Objectif | Mode | Motif | Search in | Types cochés |
|---|---|---|---|---|
| Repérer des secrets oubliés dans une config | Regex | `password\|secret\|token\|api[_-]?key` | Keys only | (sans objet) |
| Lister tous les e-mails | Regex | `[\w.+-]+@[\w-]+\.[\w.-]+` | Values only | Strings |
| Trouver des dates au format français jj/mm/aaaa | Regex | `^\d{2}/\d{2}/\d{4}$` | Values only | Strings |
| Trouver les identifiants numériques géants | Regex | `^\d{16,}$` | Values only | Numbers |
| Chercher un code exact | Regex | `^AB-\d{4}$` | Values only | Strings |
| Trouver des chaînes qui cachent du JSON | Regex | `^\s*[\{\[]` | Values only | Strings |

Astuce : l'onglet **Overview** classe déjà les chaînes par type (date, UUID, e-mail, URL, IP, couleur, nombre ou JSON
stocké dans un texte, hash, Base64). Utilisez-le pour repérer d'abord ce qui existe, puis la regex pour trouver chaque occurrence.

---

## 6. Filtre de l'onglet Table

Le champ **Find in** de la barre de filtre utilise le même moteur :

- Cochez **`.*`** pour interpréter le texte comme une regex, **`Aa`** pour la sensibilité à la casse. Validez avec **Entrée** ou **Filter**.
- La liste « Find in » permet de choisir *All columns* ou une colonne précise.
- Pour une cellule qui contient une valeur imbriquée (objet ou tableau), **chaque valeur simple** qu'elle contient est testée séparément.
  `^…$` s'applique donc à chaque valeur, pas à la cellule entière.
- Avec *All columns*, la clé de la ligne est aussi testée lorsque le tableau vient d'un objet.
- La case **Whole word** n'existe pas dans le filtre : utilisez `\b…\b`.

Exemples utiles dans le filtre :

```
^(?!\s*$)                                      Lignes dont la colonne choisie n'est pas vide
@gmail\.com$                                   Lignes avec une adresse Gmail (colonne e-mail)
^(open|pending)$                               Deux statuts précis (colonne status)
^\d{4}-(01|02|03)-                             Dates du premier trimestre (colonne date)
```

---

## 7. Cibler un champ précis avec JSONPath

Le mode Regex de l'onglet Search ne connaît pas le **nom du champ** d'une valeur (sauf en *Keys only*). Pour dire
« cette regex appliquée à ce champ seulement », passez en mode **JSONPath** et utilisez :

- `match(valeur, 'motif')` : la valeur doit correspondre **en entier** (équivaut à `^(?:motif)$`)
- `search(valeur, 'motif')` : le motif doit apparaître **quelque part** dans la valeur

Exemples (le fichier contient une liste `users` et une liste `store.book`) :

```
$..users[?match(@.email, '.*@gmail\\.com')]              Utilisateurs dont l'e-mail se termine par @gmail.com
$..users[?search(@.email, '@gmail\\.com')]               Utilisateurs dont l'e-mail contient @gmail.com
$..users[?search(@.name, '(?i)^jean')]                   Noms commençant par « jean », sans tenir compte de la casse
$..users[?match(@.email, '.+@(gmail|yahoo)\\.(com|fr)')] E-mails Gmail .com ou Yahoo .fr
$..book[?search(@.title, 'ing') && @.price > 10]         Titres contenant « ing » ET prix supérieur à 10
$.users[?(@.age >= 30)].name                             Comparaison numérique simple, sans regex
```

Règles propres à ce mode :

- Le motif est écrit **entre apostrophes**. Pour un backslash du motif, **doublez-le** : `\\.` pour un point littéral, `\\d` pour un chiffre.
- La casse est **sensible** par défaut. Utilisez `(?i)` au début du motif pour l'ignorer.
- Ces fonctions utilisent le moteur classique avec une limite de **1 seconde** par test ; en cas de dépassement ou de motif invalide, la valeur n'est pas retenue.
- La case Match case, Whole word, Search in et les types de valeurs sont ignorés en mode JSONPath.

---

## 8. Pièges fréquents

1. **Oublier les ancres** : `admin` trouve aussi `administrator`. Utilisez `^admin$` pour la valeur exacte.
2. **Caractères spéciaux** : pour chercher ces caractères tels quels, faites-les précéder d'un backslash :
   `. ^ $ * + ? ( ) [ ] { } | \`. Exemple : `3\.14`, `\(x\)`, `a\|b`, `C:\\Users`.
3. **Pas d'échappement JSON dans le champ de recherche** : les chaînes sont testées décodées. Pour trouver un guillemet,
   tapez simplement `"` ; pour un backslash, tapez `\\` ; pour un saut de ligne, tapez `\n`.
4. **`\d` et `\w` sont Unicode** dans .NET : `\d` reconnaît aussi les chiffres d'autres écritures. Pour du strictement ASCII, écrivez `[0-9]` et `[A-Za-z0-9_]`.
5. **Les nombres sont testés comme du texte** : `^5$` ne trouve pas `5.0`, et `^\d+$` ne trouve pas `1e5`. Adaptez le motif à l'écriture réelle dans le fichier.
6. **Clé et valeur mélangées** : en *Keys and values*, un motif court comme `id` retourne beaucoup de résultats. Passez en *Values only* ou *Keys only*.
7. **Lookaround sur un très gros fichier** : fonctionne, mais plus lentement (moteur classique, 2 s max par test).
   Si la recherche semble ne rien trouver alors qu'elle devrait, simplifiez le motif : un dépassement de délai est silencieux.
8. **Ligne de résultats tronquée** : la colonne *Match* du résultat affiche les 200 premiers caractères de la valeur ; la valeur complète (jusqu'à 200 000 caractères) s'affiche dans le panneau du bas.

---

## 9. Aide-mémoire de la syntaxe .NET

| Syntaxe | Signification |
|---|---|
| `.` | N'importe quel caractère sauf saut de ligne (avec `(?s)` : y compris le saut de ligne) |
| `\d` `\D` | Chiffre / non-chiffre (Unicode) |
| `\w` `\W` | Lettre, chiffre ou `_` / le contraire (Unicode) |
| `\s` `\S` | Espace, tabulation, saut de ligne / le contraire |
| `\b` `\B` | Limite de mot / pas une limite de mot |
| `^` `$` | Début / fin de la valeur testée |
| `[abc]` `[^abc]` `[a-z]` | Un caractère parmi / pas parmi / dans l'intervalle |
| `\p{L}` `\p{Lu}` `\p{Ll}` `\p{N}` | Lettre / majuscule / minuscule / nombre (catégories Unicode) |
| `*` `+` `?` | 0 ou plus / 1 ou plus / 0 ou 1 |
| `{n}` `{n,}` `{n,m}` | Exactement n / au moins n / entre n et m |
| `*?` `+?` `??` | Versions « paresseuses » (le plus court possible) |
| `(…)` `(?:…)` | Groupe capturant / groupe non capturant |
| `a\|b` | a ou b |
| `(?=…)` `(?!…)` | Doit suivre / ne doit pas suivre (moteur classique) |
| `(?<=…)` `(?<!…)` | Doit précéder / ne doit pas précéder (moteur classique) |
| `\1` | Référence au premier groupe (moteur classique) |
| `(?i)` `(?s)` `(?m)` `(?x)` | Options en ligne : ignorer la casse / `.` inclut le saut de ligne / `^ $` par ligne / espaces ignorés |

Documentation officielle (en anglais) : https://learn.microsoft.com/dotnet/standard/base-types/regular-expression-language-quick-reference

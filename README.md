# IMS Mail – hovedprojekt

Dette kodeuddrag er samlet til censor. Det viser, hvordan IMS Mail modtager, fordeler og viser e-mails. Uddraget kan ikke bygges selvstændigt.

## Læsevejledning

Start i [Gateway](Nordigo.Gateway) ved modtagelsen af en Graph-notifikation. Følg behandlingen i [EmailRoutingService](Nordigo.Jobs.EmailRoutingService/Program.cs) og [Webservices](Nordigo.Webservices). [API](IMSv3.Api) og [Web](IMSv3.Web) viser, hvordan beskederne når frem til brugeren.

Nye filer ligger i deres oprindelige mappestruktur. I hvert af de fire projekter nedenfor viser `Ændringer.diff` kun ændringer i eksisterende filer. Linjer med `+` er tilføjet, og linjer med `-` er fjernet. `@@` angiver linjenumre. Sammenligningen tager udgangspunkt i det seneste fælles commit med basisgrenen.

| Projekt | Arbejdsgren | Basisgren og fælles commit | Nye filer | Filer i diff |
| --- | --- | --- | ---: | ---: |
| Nordigo.Gateway | feature/EmailRoutingWebhook | test (`1d502d287`) | 4 | 2 |
| Nordigo.Webservices | feature/IMS-Mail | main (`36ac35859`) | 13 | 12 |
| IMSv3.Api | feature/IMS-Mail | develop (`dda5689f0`) | 32 | 36 |
| IMSv3.Web | feature/IMS-Mail | develop (`e901f05bf`) | 42 | 50 |

Web-uddraget inkluderer også lokale ændringer i `ImsMail.razor` og `ImsMail.razor.scss`.

EmailRoutingService er medtaget i sin helhed uden byggeoutput. Loginoplysninger og udvalgte miljøværdier er maskeret i kopien.

# IMS Mail

This repository shows how IMS Mail receives, routes, and displays email across five projects. It contains selected source files and changes from a larger system and cannot be built on its own.

## Follow a message

1. [Gateway](Nordigo.Gateway) receives a Microsoft Graph notification.
2. [EmailRoutingService](Nordigo.Jobs.EmailRoutingService/Program.cs) retrieves the message and applies routing rules.
3. [Webservices](Nordigo.Webservices) handles delivery and stores message data.
4. [IMSv3 API](IMSv3.Api) exposes conversations and delivery status.
5. [IMSv3 Web](IMSv3.Web) displays the inbox and lets users reply.

## Reading the changes

New files retain their original paths. Each project in the table has a `Changes.diff` file for changes to existing files. Lines starting with `+` show additions, and lines starting with `-` show removals. Each `@@` header gives the original and updated line ranges.

The comparison starts at the most recent commit shared by the feature branch and its base branch.

| Project | Feature branch | Base branch and shared commit | New files | Files in diff |
| --- | --- | --- | ---: | ---: |
| Nordigo.Gateway | feature/EmailRoutingWebhook | test (`1d502d287`) | 4 | 2 |
| Nordigo.Webservices | feature/IMS-Mail | main (`36ac35859`) | 13 | 12 |
| IMSv3.Api | feature/IMS-Mail | develop (`dda5689f0`) | 32 | 36 |
| IMSv3.Web | feature/IMS-Mail | develop (`e901f05bf`) | 42 | 50 |

The Web snapshot also includes local edits to `ImsMail.razor` and `ImsMail.razor.scss`.

The complete EmailRoutingService source is included without build output. Credentials and selected environment settings have been redacted.

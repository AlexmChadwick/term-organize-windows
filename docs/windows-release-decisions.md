# Windows release decisions

Term Organize is unofficial and is not affiliated with Northeastern University or Sandbox.

This brief is for the owner. It records published facts as of 31 December 2026. It does not buy a certificate, open an account, or change any pull request branch. Prices and eligibility can change. Recheck the cited pages before acting.

Current repo facts that affect both decisions:

- `src/TermOrganize.App/Package.appxmanifest` sets `Publisher="CN=Term Organize"`.
- `.github/workflows/windows.yml` creates a temporary self-signed certificate with subject `CN=Term Organize` and signs the CI MSIX with that PFX.
- `.github/workflows/release.yml` signs with a PFX whose subject must be `CN=Term Organize`.
- `src/TermOrganize.Core/Settings/LegalText.cs` already shows AGPL notices. `SourceOffer` still points Windows users at "the repository you built or received it from" rather than a public Windows source URL.
- `NOTICE.md` already says app-store terms may conflict with the AGPL and that only the copyright holders, including SearchNEU's, can grant an exception.

## 1. Code signing options

Microsoft's comparison of these options is at [Code signing options for Windows app developers](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options). SmartScreen behavior is at [SmartScreen reputation for Windows app developers](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).

MSIX packages must be signed, and Windows installs them only when the certificate chains to a trusted root. See [Sign an MSIX package](https://learn.microsoft.com/windows/msix/package/signing-package-overview).

Since 1 June 2023, CA/Browser Forum rules require the subscriber private key for a code signing certificate to be generated, stored, and used in a hardware crypto module certified to at least FIPS 140-2 Level 2 or Common Criteria EAL 4+. See [CA/Browser Forum Code Signing Baseline Requirements](https://cabforum.org/working-groups/code-signing/requirements/), section 6.2.7.4. An exportable PFX is therefore unlikely for a publicly trusted certificate. That matches the warning already written on [PR 45](https://github.com/AlexmChadwick/term-organize-windows/pull/45).

### Azure Artifact Signing (formerly Trusted Signing)

- **Price.** Basic is $9.99 per month for 5,000 signatures, then $0.005 per extra signature. Premium is $99.99 per month for 100,000 signatures. Billing starts when the account is created and is not prorated. Source: [Artifact Signing pricing](https://azure.microsoft.com/en-us/pricing/details/artifact-signing/).
- **Eligibility.** Public Trust certificates: organizations in the United States, Canada, the European Union, the United Kingdom, Australia, New Zealand, Japan, South Korea, Singapore, Switzerland, Norway, and Israel. Individual developers must be in the United States or Canada. Source: [Artifact Signing quickstart](https://learn.microsoft.com/azure/artifact-signing/quickstart). The Windows app docs still list a shorter organization list (USA, Canada, EU, UK). Source: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options). Treat the quickstart as the service page, and treat the mismatch as **uncertain** until the portal accepts the request.
- **Identity.** Individuals complete government ID and selfie verification. The Azure billing account must be Account Type Individual, and the legal name and address must match the ID. Organizations complete organization validation. Processing can take 1 to 30 business days. Source: [Artifact Signing quickstart](https://learn.microsoft.com/azure/artifact-signing/quickstart).
- **Certificate subject.** Individual Public Trust subjects come from the verified billing identity, including city, state or province, and country or region. Source: [Artifact Signing quickstart](https://learn.microsoft.com/azure/artifact-signing/quickstart). Whether that subject can be `CN=Term Organize` is **uncertain**. If it cannot, the MSIX publisher, package family, MCP data path, and WinGet identity all have to change together.
- **SmartScreen.** No instant trust. Reputation builds over time. A consistent publisher identity can carry reputation across releases. Source: [SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).
- **CI effort with this repo.** High. Current `windows.yml` and `release.yml` expect a PFX and Windows SDK SignTool. Artifact Signing needs the client tools, a `metadata.json` file, and a dlib. Standard SignTool alone does not work. Certificates last about three days, so timestamping is required. GitHub Actions support exists. Sources: [Sign an MSIX package](https://learn.microsoft.com/windows/msix/package/signing-package-overview), [Set up signing integrations](https://learn.microsoft.com/azure/artifact-signing/how-to-signing-integrations), [azure/artifact-signing-action](https://github.com/azure/artifact-signing-action).

### SignPath Foundation free OSS signing

- **Price.** Free for qualifying open source projects. Source: [SignPath Foundation](https://signpath.org/).
- **Eligibility.** OSI-approved license, no commercial dual licensing, no proprietary components except System Libraries, maintained, already released in the form to be signed, and documented. The certificate is issued to SignPath Foundation, which is the publisher on the certificate. Acceptance is discretionary. Source: [SignPath Foundation conditions](https://signpath.org/terms.html).
- **Individual vs org.** No personal identity check of the maintainer. SignPath verifies that the binary was built from the public repository. Source: [SignPath Foundation](https://signpath.org/). Team members must use MFA. Each signing request needs a manual approver. Source: [SignPath Foundation conditions](https://signpath.org/terms.html).
- **SmartScreen.** Microsoft describes the program as OV-level signing. Source: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options). OV-signed files can still show a SmartScreen warning until reputation builds. Source: [SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).
- **CI effort.** High. Signing is a separate SignPath request after a GitHub-hosted build uploads the unsigned artifact. Every release needs approval. Source: [SignPath GitHub trusted build](https://docs.signpath.io/trusted-build-systems/github). The publisher on the certificate would be SignPath Foundation, which does not match the current `CN=Term Organize` check in `release.yml`. Whether SignPath will sign this unofficial project is **uncertain** until they accept or decline an application.
- **Release prerequisite.** The Foundation requires the project to already be released in the form that should be signed. Source: [SignPath Foundation conditions](https://signpath.org/terms.html). This repo currently says no release has been published.

### Traditional OV certificate

- **Price.** Microsoft says typically $150 to $300 per year. Source: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options). The MSIX signing overview says $300 to $500 per year. Source: [Sign an MSIX package](https://learn.microsoft.com/windows/msix/package/signing-package-overview). DigiCert's public page currently lists a code signing subscription starting at $44 per month, $696 for 12 months, plus a possible $120 hardware token. Sources: [DigiCert code signing certificates](https://www.digicert.com/signing/code-signing-certificates), [DigiCert token price note](https://knowledge.digicert.com/alerts/code-signings-new-private-key-storage-requirement). Use the CA checkout page for the actual quote.
- **Eligibility.** Worldwide, subject to the CA. The CA validates the organization or individual. Microsoft says to allow several business days. Source: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options). DigiCert requires MFA for code signing. Source: [DigiCert code signing certificates](https://www.digicert.com/signing/code-signing-certificates).
- **SmartScreen.** Same as Artifact Signing: warning until reputation builds, verified publisher name shown. Source: [SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).
- **CI effort.** High if the key stays on a USB token, because a GitHub-hosted runner cannot use that token. Medium if the CA cloud HSM can sign from CI. Current workflows still assume a PFX file. DigiCert documents GitHub and CI integrations for its cloud HSM. Source: [DigiCert code signing certificates](https://www.digicert.com/signing/code-signing-certificates). The issued subject is **uncertain** until the CA completes validation, and it may not be `CN=Term Organize`.

### Traditional EV certificate

- **Price.** Microsoft says $400+ per year. Source: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options). DigiCert lists $62 per month on the same public page as OV. Source: [DigiCert code signing certificates](https://www.digicert.com/signing/code-signing-certificates).
- **Eligibility.** Worldwide, with stricter identity checks than OV. Source: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options).
- **SmartScreen.** EV no longer bypasses SmartScreen. Microsoft removed that behavior in 2024. Paying the EV premium only to avoid warnings is no longer justified. Sources: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options), [SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation). DigiCert's CertCentral docs still say EV provides immediate SmartScreen reputation. Source: [DigiCert code signing certificates in CertCentral](https://docs.digicert.com/en/certcentral/get-started/certificate-types-and-benefits-in-certcentral/specialized-certificate-types/code-signing-certificates.html). Prefer the Microsoft pages for Windows SmartScreen behavior.
- **CI effort.** Same hardware-key constraint as OV. High for this repo's current PFX workflow.

### Self-signed certificate plus winget

- **Price.** Free.
- **Eligibility.** Anyone can create one. No CA identity check.
- **SmartScreen.** Same class of warning as an unsigned file. Public users who have not installed the certificate as a trusted root see a strong block. Microsoft says self-signed certificates are for local testing or managed enterprise trust, not public distribution. Sources: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options), [SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).
- **winget.** winget can install MSIX. Source: [Use WinGet](https://learn.microsoft.com/windows/package-manager/winget/). Windows still requires a trusted signature to install an MSIX. Source: [Sign an MSIX package](https://learn.microsoft.com/windows/msix/package/signing-package-overview). winget does not make a self-signed MSIX trusted on a stock PC. Whether a community winget submission of a self-signed MSIX would be accepted is **uncertain**. The published submission rules require a virus-free installer from the publisher, silent install, and accurate metadata. They do not state a public-trust signing rule. Sources: [Submit your manifest](https://learn.microsoft.com/windows/package-manager/package/repository), [Windows Package Manager repository policies](https://learn.microsoft.com/windows/package-manager/package/windows-package-manager-policies).
- **CI effort.** Low. This is what `windows.yml` already does.

### Store-only signing

- **Price.** Free for an MSIX submitted to the Microsoft Store. Microsoft re-signs the package after certification. Individual developer registration is free in the current onboarding flow, with government ID and selfie verification. Sources: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options), [Free developer registration for individual developers](https://learn.microsoft.com/windows/apps/publish/whats-new-individual-developer).
- **Eligibility.** Individual or company Partner Center account. Worldwide Store distribution. Source: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options).
- **SmartScreen.** Store-installed MSIX apps are signed by Microsoft and do not show SmartScreen download warnings. Source: [SmartScreen reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation).
- **Limit.** Store signing covers the Store package only. GitHub MSIX, portable ZIP, and winget installs still need a publicly trusted signature. An MSI or EXE submitted to the Store must already be signed by a Trusted Root Program CA. Source: [Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options).
- **CI effort.** Medium for a Store-associated package. Current workflows do not create a Partner Center identity or upload a Store package. Store identity values replace `CN=Term Organize` for that package. The exact Partner Center publisher string is **uncertain** until a Store account exists.

## 2. AGPL-3.0, the Microsoft Store, and winget

### What current Store terms say

The Microsoft Store Policies version 7.20 do not contain a GPL, AGPL, or copyleft ban. They do require that product content be original, licensed, or otherwise permitted by law. Source: [Microsoft Store Policies](https://learn.microsoft.com/windows/apps/publish/store-policies). In July 2022 Microsoft removed the earlier rule that banned charging for open source or other free software. Source: [Store Policies change history](https://learn.microsoft.com/windows/apps/publish/store-policies-change-history).

The App Developer Agreement version 8.11, effective 17 April 2026, defines FOSS as software under an OSI-approved license. AGPL-3.0 is OSI-approved. Sources: [App Developer Agreement 8.11](https://cdn-dynmedia-1.microsoft.com/is/content/microsoftcorp/microsoft/store/documents/legal/ada/fy26/MS.Store.ADAv8.11.US.EN.pdf), [OSI AGPL-3.0](https://opensource.org/license/agpl-3-0).

That agreement says:

- FOSS material is excluded from the publisher's grant of rights to Microsoft.
- If any part of the app is under a FOSS license, the publisher is solely responsible for compliance, including source-code availability.
- The publisher, not Microsoft, licenses the app to customers and may supply its own license terms for the Store listing.
- If the publisher supplies no license, the Standard Application License Terms apply.
- Apps that contain FOSS must still pass certification.
- If a FOSS claim arrives, the publisher must remedy it, for example by delivering source or removing the FOSS.

Source: [App Developer Agreement 8.11](https://cdn-dynmedia-1.microsoft.com/is/content/microsoftcorp/microsoft/store/documents/legal/ada/fy26/MS.Store.ADAv8.11.US.EN.pdf), sections 3.b, 3.c, 3.i, 5.a, and the FOSS claims clause.

The default Standard Application License Terms restrict reverse engineering, extra copies, and transfer, unless the app comes with separate terms. Source: the same agreement, Exhibit G. Those default terms conflict with AGPL rights. A Store listing for this app therefore needs the AGPL attached as the customer license. Whether Partner Center will display that license to every customer is **uncertain** until a submission is prepared. The submission checklist lists "Additional license terms" as optional. Source: [Create app submission for MSIX apps](https://learn.microsoft.com/windows/apps/publish/publish-your-app/msix/create-app-submission).

A 2011 FSF post described an older Microsoft agreement that treated GPLv3 and AGPLv3 as excluded licenses. Source: [Windows Phone 7 and Xbox ban GPL software](https://www.fsf.org/blogs/licensing/windows-phone-gpl-ban). That clause is not in the current Store ADA quoted above.

### What winget terms say

Windows Package Manager repository policies require accurate metadata, a safe and testable product, and content that the publisher has the right to distribute. They do not mention GPL, AGPL, or a source-offer rule. Source: [Windows Package Manager repository policies](https://learn.microsoft.com/windows/package-manager/package/windows-package-manager-policies). winget is a manifest and installer channel. AGPL duties still apply to the binaries the installer delivers.

### What AGPL-3.0 requires for this app

The license text is at [GNU AGPL v3](https://opensource.org/license/agpl-3-0). The same text is in `LICENSE`.

- Keep copyright, license, and warranty notices, and give recipients a copy of the license. Section 4.
- Modified source must carry modification notices and stay under AGPL. Interactive interfaces must show Appropriate Legal Notices: copyright, no warranty, permission to convey, and how to view the license. Section 5.
- Object-code distribution must also convey Corresponding Source, or a written offer, or equivalent network access with clear directions next to the object code. Sections 1 and 6.
- If the work is conveyed in or for a User Product, Installation Information is required when the conveyor can still install modified object code. Whether a Windows PC is a User Product for this app is **uncertain**. The conservative reading is to publish the build scripts with the source.
- If a modified version supports remote network interaction, it must offer Corresponding Source to those remote users. Section 13. This Windows app is a local desktop client. Whether any of its network features count as remote interaction under section 13 is **uncertain**. Keeping a public source URL is the conservative step either way.
- `NOTICE.md` is the project's attribution file for SearchNEU and course-data notices. AGPL section 4 requires keeping intact notices that the license and warranty disclaimer apply. SearchNEU attribution is also a project rule in this repository.

Current gaps on `main`:

- Settings already show license text through `LegalText`.
- `LegalText.SourceCodeUrl` still points at the Apple repository.
- `LegalText.SourceOffer` does not give a public Windows source URL.
- A public GitHub release of the Windows tree would supply the missing Corresponding Source location, if the release page and the app both name that URL.

### Precedent on the Store

These Store listings exist today. They show that Microsoft currently distributes copyleft apps. They do not prove that this app will pass certification.

- GIMP is on the Store and is GNU GPL software. Sources: [GIMP on the Microsoft Store](https://apps.microsoft.com/detail/9pnsjclxdz0v), [About GIMP](https://www.gimp.org/about/).
- VLC is on the Store and is GPL software. Sources: [VLC on the Microsoft Store](https://apps.microsoft.com/detail/xpdm1zw6815mqm), [VideoLAN legal](https://www.videolan.org/legal.html).
- OpenStudio is on the Store and states that it is released under GNU AGPLv3. Source: [OpenStudio on the Microsoft Store](https://apps.microsoft.com/detail/9n3mq442vxgw).

SearchNEU remains a separate copyright holder. `NOTICE.md` says only those holders can grant an exception if Store terms conflict with the AGPL. Current ADA text puts FOSS compliance on the publisher and does not itself ban AGPL. Whether SearchNEU's holders must separately approve a Store listing is **uncertain**. Ask them before any Store submission.

## Recommended option

Do not submit to the Microsoft Store for the first public release.

Ship a GitHub release and a winget manifest only after the packages carry a publicly trusted signature. Keep the Store closed until the AGPL is attached as the customer license, the Windows source URL is public, and SearchNEU's holders have answered the Store question.

For signing, use this order:

1. If the owner is an individual in the United States or Canada, or an eligible organization, check Artifact Signing eligibility in the Azure portal before paying for a CA certificate.
2. If Artifact Signing is unavailable, apply to SignPath Foundation.
3. If SignPath declines, buy an OV certificate with a cloud HSM or hardware token. Skip EV unless a buyer specifically requires EV.

Do not use the current self-signed CI certificate for a public MSIX. Do not rely on Store signing alone if GitHub or winget builds will also be published.

Any publicly trusted option other than a certificate whose subject is exactly `CN=Term Organize` requires a package-identity change before the first signed release. Make that decision before tagging.

## Exact steps for the owner

These steps are for the owner. This branch does not perform them.

1. Confirm the signing identity: individual or organization, and country. Compare that with the Artifact Signing quickstart.
2. If Artifact Signing looks eligible, open the Azure portal and read the identity-validation form. Do not create a paid account until the form is available and the certificate subject preview is known.
3. If Artifact Signing is not available, apply at [signpath.org](https://signpath.org/) and wait for acceptance or refusal.
4. If both of those fail, get an OV quote from a CA and choose cloud HSM or a hardware token. Do not expect an exportable PFX.
5. Record the certificate subject. If it is not `CN=Term Organize`, plan the MSIX publisher, package family, MCP path, and WinGet ID change before any public build.
6. Change the release workflow so it can sign with the chosen service. The current PFX path in `release.yml` will not work for Artifact Signing, SignPath, or a non-exportable CA key.
7. Publish the Windows source at a stable public URL. Point `LegalText.SourceCodeUrl` and `LegalText.SourceOffer` at that URL. Keep `LICENSE` and `NOTICE.md` in the app and in the download.
8. Tag and publish a GitHub release only after the signed packages verify on a clean Windows PC.
9. Submit a winget manifest only after the GitHub release URLs and hashes exist.
10. Leave the Microsoft Store closed until the listing carries AGPL as the customer license, the source URL is public, and SearchNEU's holders have answered. Then create a free individual or company Store account only if Store distribution is still wanted.

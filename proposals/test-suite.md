# Test suite review
<!-- {% raw %} -->

As of 2026-10-23. Sources: the `Regira-Packages` repository, branch `wip` at `4d3d479`, all 37 test projects under `tests/` plus `Entities.TestApi` and `Testing.Library` (about 70k lines). Seven read-only reviews, one per area, read every test file and the source each test calls. A sample of their claims, every security claim among them, was rechecked against the code, and one was proven by a probe (W2). Timings were measured on a snapshot of the tree built from scratch: `dotnet test --no-build --filter "TestCategory!=Network"`, Docker and LocalDB up, a local MongoDB service running.

**Status: phases 1 (W1–W57) and 2 (speed, as easy wins) built and shipped in 6.6.1; see *Phases 1 and 2*. Phases 3–5 are proposals, and none has started; see *Where it stands*.**

File and line references in sections 2–5 are those of `4d3d479`. Phases 1 and 2 and the releases since moved many of them, so find a test by its name.

## Where it stands

As of 2026-12-08, on `wip` at `99cc043` (6.7.0, unreleased). Checked by reading the tree and its history; nothing was built or run, and no count or timing on this page was measured again. The commits this page names are not in the branch's history: phases 1 and 2 arrived squashed in *Release 6.6.1* (`bd1adef`, 2026-10-28).

**Done.**

- Phase 1: the 57 wrong tests, checked and fixed (*Phases 1 and 2*).
- Phase 2: P1, P2, P7, P8 and P12, and P4, P6 and P9 in part (*Phases 1 and 2*).
- The ten library defects, S1 to S10, shipped as fixes in 6.6.1. One test is still ignored on a library gap: PaddleOCR's `Read_Dutch`.

**Not started: sections 2, 3 and 4, and P10.** Every item sampled from them is as the review found it:

- U5: the three empty `GlobalTestSetup.cs` files, `DAL.EFcore.Testing/QueryBuilderTests.cs`, `Testing.Library`'s `Blogs/` and `Farm/`, and the unused helpers it names are all present.
- U4: 18 commented-out test attributes remain, in the Barcodes, Excel, Mollie, Skia builder and `DictionaryUtilityTests` files.
- C1: 56 calls to the classic assert classes. `CONTRIBUTING.md` still names two xUnit projects; the third is `Entities.Mediator.Testing`.
- C3 and C4: no `tests/Shared` folder and no `TestAssets` helper; the asset-path spellings are all in use; `Office.Word.testing/Abstractions/Facts.cs` still reads PDFs with Docnet.
- C6: `[Platform]` is on two fixtures, neither of them a GDI, Spire, SelectPdf or UziGranot one. `LicenseStatusClientTests` and `WordClientRequestTests` are still tagged `Network`.
- C7: `DAL.MySQL.Testing` and `Media.Testing` have no `Properties/AssemblyInfo.cs`. `DbContextNormalizerTests` is still `ParallelScope.None` and `UseDefaultsAutoWiringTests` still `[NonParallelizable]`.

**Closed already inside those sections.** Phases 1 and 2 and the work after them took these along; each is marked where it stands below:

- U1: `Convert_To(Html)` went in P2.
- U4: the commented-out `RegexTests` cases run again since S1 and S7, and the SSH fixtures lost their `[Ignore]` when they moved to an SFTP container.
- U8: W51 rewrote the hierarchy check of `TimerTests`. Its timing is still recorded and never asserted.
- M1: W35 built the magic-byte, crop and alpha checks. `Resize` and `GdiImageTests.cs:20` are open. No red test is expected any more: S2 and S3 are fixed.
- C6: the MongoDB fixture has its own category, `MongoDb`. It still needs a server on localhost.
- C9: SSH has a container per fixture. Azure is open.

**Changed around it since 6.6.1.**

- **The categories.** `CONTRIBUTING.md` now gives the inner loop as `TestCategory!=Containers&TestCategory!=LocalDb&TestCategory!=MongoDb&TestCategory!=Network`, with `Browser` as a fifth to leave out. In the tree: `Network` on 17 fixtures, `Containers` on 8, `License` on 3, `Browser` on 2, and `LocalDb`, `MongoDb` and `FFMpeg` on one each. "Offline" on this page still means what it measured: `TestCategory!=Network`, with Docker, LocalDB and a local MongoDB up.
- **Tests this review never read.** Under `tests/`, 32 source files changed since `bd1adef`, by about 4,900 added lines, beside the package and target-framework changes in 39 project files. The new test files are `AttachmentLinkServerOwnedTests`, `ComplexReactorTests`, `EntityRefusalTests`, `SearchObjectListTests`, `AccountControllerHookTests`, `AccountSignInServiceTests`, `ZipCrcTests`, `CsvMappingTests`, and the scheduling tests in `Hosting.Testing/Scheduling` (a contract fixture run against the in-memory, Quartz and Hangfire backends, and the cron parsers). `ReactorTests` grew by 475 lines and `IdentityControllerTests` by 269. None of it was read under the five lenses or run against a mutant.
- **One of them repeats M3.** `EntityRefusalTests` asserts the status and the detail of a 403 or 404 on every write of both surfaces, through an `AssertProblem` of its own, and never reads the row back. Its helper is where M3's shared one can start.
- **A third target framework.** 6.7.0 adds `net11.0` to every package. The three multi-target test projects (`Entities.Testing`, `Web.Security.Testing`, and the `Testing.Library` they share) run `net8.0`, `net10.0` and `net11.0`, so their share of a run grows by about half, and P6's host counts are per target framework. The other 36 test projects, and GuideVerifier, target `net11.0` only.

**What is left, in order.**

1. **Measurable results** (M1–M10, step 3), with the typed `SortBy` case W22 left open and the read-backs for `EntityRefusalTests`.
2. **Useless tests and consistency** (U1–U9, C1–C10, step 4), with D2 and D4.
3. **The parallel run** (step 5). Phase 2 found that its length is set by the PDF renders, the SQL Server containers and Word. So P10 goes together with the half of P4 that phase 2 skipped, one container per provider per assembly, and the final measurement includes the `net11.0` leg.
4. **A pass over the tests added since 6.6.1**, under the *Wrong* lens first.

The other items phase 2 skipped (P3, P5, P11, and the rest of P6 and P9) stay skipped for the reasons its table gives.

**Decisions.** D1 and D6 are settled by what was built, and D3 needs no action. D2, D4 and D5 are open (see *Decisions*).

## Answer

**The suite is healthy, and most of its weak spots sit in one older layer.** All 4,698 offline tests pass and 29 are skipped. The newer tests do what they should: exact values, a contract summary, a control that proves the hazard, and a read-back after a write. Examples are the Entities archive, attachment, concurrency and reactor fixtures, the Word scenarios, Invoicing, the IO containment tests and `LicenseStatusTests`. The problems cluster in the older tests: the Drawing operations, the Barcodes writers, the IO storage helper, the DI registration matrix, the Entities.Web CRUD classes, Normalizing and the Office client network tests.

| Lens | What was found | Where it matters most |
|---|---|---|
| Wrong | 57 findings, most about one test and some about a group, that cannot fail, pass for the wrong reason or pin a wrong value (W1–W57) | The refresh-token race (W1) and Entra expiry (W2) tests: they claim security properties they do not check |
| Useless | About 60 duplicates, tests of the BCL, EF or the test's own code, and dead files (U1–U9) | The PrimerTests/InterceptorTests pairs, the four superseded attachment tests |
| Not measurable | Outputs written for a person to look at, `length > 0`, `Is.Not.Null`, loose `Contains` (M1–M10) | Drawing operations, barcode writers, Word `Convert_To`, refused writes never re-read |
| Inconsistent | Three frameworks' assertion styles, five naming styles, five asset-path spellings, four gating patterns (C1–C10) | Asset paths that break under `--artifacts-path` and on Linux |
| Slow | Measured: 390 s run one project at a time, 136 s as the parallel full run | Five items take most of the time (P1–P5) |

Fixing the wrong tests (phase 1) is the work that pays most. Some of those fixes will turn red, because the weak tests were hiding library defects. S1–S8 lists those defects with the others found in passing. The speed-ups (phase 2) change no assertion. **Estimate:** the parallel full run drops from 136 s to roughly 80–90 s, and the machine time from 390 s to about 260 s. This is an estimate, to be measured after each phase.

## Measured

Each project was run on its own, one after the other, then together as `dotnet test Regira-Packages.slnx`.

| Project | Offline tests | Alone (wall) | In the parallel run¹ |
|---|---:|---:|---:|
| Office.PDF.Testing | 173 | 56.7 s | 106 s |
| Office.Word.testing | 631 | 52.9 s | 94 s |
| Drawing.Testing | 152 | 22.6 s | 83 s |
| Entities.Web.Testing | 305 | 22.4 s | 61 s |
| Entities.Providers.Testing | 36 | 21.3 s | 89 s |
| DAL.PostgreSQL.Testing | 27 | 17.9 s | 4 s |
| DAL.SqlServer.Testing | 37 | 17.4 s | 55 s |
| Web.Analytics.Testing | 148 | 14.8 s | 13 s |
| Entities.Testing (net8 + net10) | 1,197 | 13.2 s | 25 + 20 s |
| Media.Testing | 16 | 11.3 s | 38 s |
| Office.OCR.Testing | 17 | 11.0 s | 49 s |
| Web.Security.Testing (net8 + net10) | 479 | 10.9 s | 25 + 23 s |
| Office.Barcodes.Testing | 94 | 10.3 s | 16 s |
| 24 other projects | 1,386 | 2.8–8.2 s each | up to 31 s; System.Testing 49 s² |
| **Total** | **4,698** | **390 s** | **136 s wall** |

¹ The duration the test host reports under contention. It leaves out fixture set-up such as a container start, which is why DAL.PostgreSQL looks short.
² System.Testing starts processes, which slow down when the CPU is busy; alone it takes 5.6 s.

- **Fixed cost per assembly:** `dotnet test --no-build` on a 27-test project takes 1.7 s warm, of which the tests take 0.3 s.
- **Slowest single tests** (each project run alone):
  - Skia `Test_MakeOpaque` on `img-1..4.jpg`: 9.9–12.9 s each, 47 s in total
  - The first Playwright render: 12.8 s
  - `Add_Text_No_Params` on GDI and Skia: 11.9 s and 10.3 s; each drawn text is read back with a new PaddleOCR predictor
  - Syncfusion `A_Template_That_Includes_Itself_Fails`: 11.0 s
  - Syncfusion and Aspose `Nested_Documents_Do_Not_Wear_Out_The_Service`: 9.4 s and 8.9 s
  - PaddleOCR `Read_English` and `Read_Dutch`: 7.8 s each
  - The first test in each Entities.Web class, which builds the host: about 6 s
- **Disk per run:**
  - 240 MB written to `tests/*/Assets/Output`: Drawing 122 MB, Word 81 MB, PDF 35 MB.
  - Another 125 MB copied into `TestResults` when a TRX logger runs (measured; the IDE plausibly does the same), because Word and PDF attach every output (`WordAssetsTestsBase.cs:60,72`, `PdfAssetsTestsBase.cs:58,62`).
- **Build:** the test projects build with a few nullable warnings, `CA1416` on the GDI tests (no platform guard, see C6), and one `NUnit2009` false positive (`AES_Tests.cs:76` compares two encryptions on purpose). The package advisories (`NU1902`/`NU1903`) are the documented ImageSharp pin and AutoMapper range, plus `System.Security.Cryptography.Pkcs` 9.0.11, which `Testcontainers.MsSql` brings into Entities.Providers.Testing only.

## 1. Wrong tests

Done in phase 1: 57 findings (W1–W57), 45 confirmed, 10 partly, 2 rejected. Each fix was proven against a broken copy of the source, on which the old test passed and the new one fails. The fixes are in the tree since *Release 6.6.1*; *Phases 1 and 2* lists what stays open.

## 2. Useless tests

Delete or merge. None of these carries a check that another test lacks, unless the row says so.

- **U1. Duplicated pairs.**
  - Entities.Testing:
    - The 8 PrimerTests/InterceptorTests pairs: parameterize over container and interceptor path, as `PrimerDiscoveryContractTests` does.
    - `ArchivedRoundTripTests.cs:413` = `:188`.
    - `StartupValidationTests.cs:89` ≈ `:54`.
    - `AttachmentFilterTests.cs:71` ⊂ `:59`.
    - `AttachmentFileNameTests.cs:51` ⊂ `AttachmentConversionTests.cs:15`.
    - The fixture pairs NonIntKeyed/SoftDeleteLeak and AttachmentSync/ArchivedOwnerSync: merge each into one fixture.
  - Entities.Web: `Update_FileName`, `Update_File`, `Update_Entity_And_Replace_Attachment` and `Update_FileName_By_ObjectEntity_Update` are covered by the newer route tests; fold `Update_File`'s new-id check into `New_Bytes_Replace_The_File("file")`. Also `EntityValidatorWebTests.cs:209` = `:237`, and the `Get_404` tests ≈ `Insert_And_Force_404` (one `Details_Of_A_Missing_Id_Is_404` theory per controller).
  - Word and PDF:
    - `Convert_To(Html)` = `Convert_To_Html_Is_Self_Contained` (byte-identical outputs). Done in phase 2 (P2).
    - `Page_Takes_Format_And_Orientation(A4, Portrait)` = the default test: make it `(A4, Landscape)`, which is untested.
  - Office:
    - `OcrClientTests.Read_Returns_Text`.
    - `MessageParserClientTests.Parse_Msg_HasFrom`.
    - `TesseractTests.Test_With_Defaults` = `Read_English`.
    - Four `MessageObjectTests` covered by `Create_MessageObject`.
    - `GdiDrawPositionTests.Build_Images` = `GdiImageBuilderTests.Build_Images`.
    - `CsvTests.Write_Products_Dic`.
    - `DrawingPositionExtensions.cs:380–381` checks the same pixel twice.
  - Common and IO: `StorageTestHelper.Test_Filter_By_Folder` = `Test_Filter_Recursive`; `EnumTests.cs:52–92, 101` repeat earlier tests; `FileNameTests.EnsureContained_*` overlaps `ContainmentTests`.
  - Web.Security: four copies of "anonymous welcome"; `LicensingTests.cs:138` = `:161`.
- **U2. Tests of something other than Regira code.**
  - `EntityTests.Test_Types` (interface declarations).
  - `ZipUtilityTests.Test_ZipArchive` (`System.IO.Compression`).
  - `MinimalApiTests.Create_Client` and `Get_404` (ASP.NET routing).
  - `ServiceTests`' 7 resolution tests (`Is.Not.Null`; DI's matrix covers them).
  - `AccountEmailOptionsTests` (a lambda the test wrote): keep it as a guide-snippet test and say so.
  - `NormalizingTests.cs:47–48` asserts the test's own `PeopleNormalizer`.
- **U3. Assertions of the arrange step.**
  - `PrimerTests.cs:487–489`.
  - `RepositoryTests.cs:62, 108, 126` (MongoDB).
  - `TestFor1Services.cs:69–70` and `TestFor4Services.cs:243/245` asserted twice.
  - `TestWithoutDbContext.cs:130`.
  - `ConcurrencyTokenMarkerTests.cs:244`.
- **U4. Permanently ignored or commented-out tests with no stated reason.**
  - Commented out: `ZXingQRCodeTests.cs:30`, `SpireBarcodeTests.cs:34`, the EPPlus/ClosedXML typed tests, `MollieTests.cs:30`, `SkiaImageBuilderTests.cs:19`, `DictionaryUtilityTests.cs:460–501`. The `RegexTests` cases (`:145, 154`) run again since S1 and S7.
  - Ignored with a reason that no longer holds: `SshStorageTests`/`SshFileProcessorTests` `[Ignore("wait for proper config")]`. Done after phase 1: the fixtures run against an SFTP container of their own.
  - Per AGENTS.md, a backend gap becomes an ignored test that says why; everything else is deleted.
- **U5. Dead files.**
  - Empty `[SetUpFixture]`: `Entities.Testing/GlobalTestSetup.cs`, `Entities.DependencyInjection.Testing/GlobalTestSetup.cs`.
  - An empty `[ModuleInitializer]`: `Entities.Web.Testing/GlobalTestSetup.cs`.
  - A "ToDo" fixture: `DAL.EFcore.Testing/QueryBuilderTests.cs`.
  - Fully commented out: `PeopleContext.cs`, `DepartmentNormalizer.cs`, `ItemWithCoursesNormalizer.cs`.
  - Unused helpers: `CourseQueryFilter3`, `CourseRepository3A`, `CourseManager3A`, `EntitiesStartup.cs`, `PersonNames.NL`, `Docx.HeaderText`, `DummyPersonNormalizer`, `AnyNormalizer`.
  - TestApi:
    - `PersonSortQueryBuilder`.
    - The Mapster and Azure project references with their commented code.
  - Testing.Library: `Blogs/` and `Farm/`.
  - `ProviderHarness.cs:109–112`, an `Assert.Ignore` that `Assume` before it makes unreachable.
- **U6. Unused output.**
  - `WordClientTests`/`PdfClientTests` create an Output folder and never write to it.
  - `transparent-400x300.jpg` is identical to `white-400x300.jpg` and never used.
- **U7. `Testing.Library`.** `People.All` (`Data/People.cs:14`) omits David, so `DbContextNormalizerTests` never checks him. `Contoso/Diagram.cd` is stale.
- **U8. Timing measured and never asserted.** `TreeList.Testing/TimerTests` records Min/Max/Avg with `DateTime.Now`. The hierarchy check is W51's, done in phase 1. Drop the timing, or mark it `[Explicit, Category("Perf")]`.
- **U9. EF premises.**
  - `DeleteCycleTests.cs:185, 200, 217, 429`.
  - `AttachmentForeignKeyValidatorTests.cs:135`.
  - `QuerySortingTests.cs:80`.
  - `RelatedCollectionTempIdTests.cs:162`.

  Keep them, and name them `Control_…` as `SynchronousSaveChangesTests` does, so a failure reads "EF changed".

## 3. Results not measurable enough

Each item gets an independent check: a read-back through a separate reader, an exact value from the fixture, or a pixel or size fact.

- **M1. Drawing operations.** Use a generated input with known alpha:
  - Alpha must be 0 exactly where the key colour was, and 255 everywhere after `MakeOpaque`.
  - Check the output format by its magic bytes.
  - Crops are half × half, and their centre pixel equals the source pixel.
  - `Resize` gives a long side of exactly 1024 with the aspect ratio kept to within 1 px.
  - `GdiImageTests.cs:20`: width and height `Within(1)` of 42.4.

  The magic bytes, the crops and the alpha checks were built in phase 1 (W35). `Resize` and `GdiImageTests.cs:20` are open. S2 and S3 are fixed, so none of these is expected to turn red.
- **M2. Barcode and QR writers** (`BarcodeTestsBase.cs:38–56`, `QRCodeTestsBase.cs:38–50`, Clients `Create_*`). These check only that the byte array is not empty. Decode with ZXing as an independent oracle and compare with the input; assert both width and height.
- **M3. Refused writes are never re-read** (Entities.Web):
  - `ConcurrencyTokenControllerTests.cs:55, 106`.
  - `EntityErrorResponseTests.cs:249`.
  - `EntityValidatorWebTests.cs:227, 272`: only Delete checks.
  - `PersonControllerTests.cs:233`.
  - `EntityEndpointTests.cs:278`.

  - `EntityRefusalTests` (added in 6.6.3): the 403 and 404 on every write, an attachment upload among them.

  After every 400, 403, 404 or 409, read back through a fresh context and assert the row and the stored file are unchanged: "refused but partly written" is exactly the bug class the write pipeline guards against. Problem bodies get one shared `AssertProblem` (key, message, title, type) instead of key-only checks (`DomainActionExceptionTests.cs:33`, `ConcurrencyTokenControllerTests.cs:172`). `EntityRefusalTests` has one for status and detail, which the shared one can grow from.
- **M4. Status-only refusals** (Web.Security). One helper asserts the 401 status plus the `WWW-Authenticate` `error_description`. The malformed-token 400s (`IdentityControllerTests.cs:306–382`) check the body shape, as `BadRequest_Bodies_Take_Three_Shapes` does. Parse cookie attributes with `SetCookieHeaderValue` (`CookieAuthenticationTests.cs:56`).
- **M5. Word conversions.**
  - `Convert_To` (`WordTestsBase.cs:2175`, 18 cases) checks only the format: read the content per format (PDF text and page count, the DOCX facts, HTML with tags stripped, ODT/EPub text).
  - `GotenbergTests.cs:119`: assert the excerpts, 2 A4 pages.
  - `GetText`: compare the word sequence.
  - `DocumentBuilder_Builds_Paragraphs_And_Headers` (`:2517`): `Has.Some.Contains("Header")` passes with one header missing.
  - The conditional-block scenarios (`:807, 854, 894, 1006, 1156, 1184`): use `Texts(facts)` as the loop scenarios do.
  - Exact counts where `>=` is used (`:484, 516, 572`).
  - The rewind check (`AssertReadableWithoutRewind`) on every Word output, not just Mini.
- **M6. PDF.**
  - `GetTextPerPage` compares sorted characters, an anagram check: compare sorted words.
  - `ImagesToPdf`: each page's image keeps its input's aspect ratio.
  - PDF Gotenberg header and body use the same text: use different strings.
- **M7. Office clients** (network suites).
  - Split, merge, image and HTML conversions: page counts, image sizes and extracted text.
  - Word: `%PDF` and the text.
  - Excel: read back sheet names and rows.
  - OCR: reuse `EXPECTED_EN`/`EXPECTED_NL`.
  - Mollie: `tr_` id plus a `Details` round trip that doesn't depend on existing account data.
  - MailKit: read the message back by subject from Mailpit; the helper exists.
- **M8. Storage scenarios** (`StorageTestHelper`, every backend).
  - Exact identifier sets from `TestFilesCreator`.
  - Bytes with `Is.EqualTo`, not the order-blind `EquivalentTo` (also `GitHubStorageTests.cs:81, 95`).
  - `LastModified` bounded on both sides.
  - Contents checked in the zip and containment tests.
- **M9. Entities and DAL.**
  - `With_Defaults` asserts exact counts, including the normalized-content builder, the concurrency primer and the 10/100 paging defaults.
  - `First()`-only checks become full type lists.
  - MongoDB CRUD and PostgreSQL overwrite tests read back (a marker table proves the restore recreated the database).
  - SQL Server `Clone` and EFcore `Diacretics`: per-property and literal expectations instead of values from the code under test.
  - Entities.Testing:
    - Fresh-scope read-backs in `PrepperTests.cs:195, 284`.
    - The 16 split constraints `Has.Some.Contains(a).And.Some.Contains(b)`, which two different log lines can satisfy, become the same-item form (list in the Entities review: `StartupValidationTests.cs:68, 144, 170, 260, 465, 757, 770`, the four validator fixtures, `ValidatorTests.cs:1106`).
    - `"|first|second"` exact in `PrimerDiscoveryContractTests.cs:112, 120`.
- **M10. Smaller exactness fixes.**
  - Normalizing `Is.Not.EqualTo(source)` becomes literal outputs.
  - `RefreshTokenTests.cs:20, 140, 224`: expiries near now + the lifespan; the family ceiling after one refresh; a 43-character token.
  - `AnalyticsEndpointsTests.cs:97, 120`: assert `store.LastStatsQuery`, not numbers the test store computed.
  - `PageViewWriterTests.cs:157, 307`: the stored masked IP and the warning.
  - Web.HTML `Razor_Order_Model` (×3): a fixed `Created` and the full HTML.
  - VCards writers: write then read, compared field by field.
  - CSV writers: seeded Faker plus a typed read-back.
  - Snapshot frames at 1.0 s and 2.5 s hash differently.
  - Unseeded `Random`/Bogus/`DateTime.Now` data (Entities.Web seeds, CSV, TreeList) becomes fixed values.

## 4. Consistency

The dominant pattern is already good. These rules write it down, and the list after them names what deviates. **Rename and restyle only when a file is touched for another reason**; a mass rename fixes no defect.

- **C1. Frameworks.**
  - NUnit 5 with `Assert.That` in 34 projects.
  - xUnit 2.9.3 in the three that host ASP.NET in process: Entities.Web (xUnit asserts), Web.Security (Shouldly) and Entities.Mediator. CONTRIBUTING names only two.
  - Recommendation: keep the split and write it down (D2).
  - Drop the roughly 55 `ClassicAssert`/`CollectionAssert` calls, mostly in Common, Barcodes, Mail, Payments and MongoDB `RepositoryTests`.
- **C2. Names.**
  - Test methods have five styles: `Test_Snake`, `TestPascal`, `Method_Scenario_Result`, short legacy names (`Resize`, `Read_Dutch`) and sentence style. One project, PostgreSQL, uses lower-case sentences. Sentence style (`A_Rejected_Delete_Of_A_Link_Leaves_Its_Attachment_Unmarked`) is the majority; use it for new and touched tests.
  - Classes: the `*Tests` suffix (not `TestFor1Services`), one class per file.
  - Files: `EPPlustTests.cs`, `UziGranotQRCodeTests.cs` holding `UziGranotTests`, `MailerTests.cs` holding `MailerTestsBase`.
  - The `Office.Word.testing` project and namespace use a lower-case `t`. Renaming them touches the solution and paths; do it once, with C3.
- **C3. Asset paths.** There are five spellings:
  - `AssemblyUtility.GetAssemblyDirectory() + "../../../"`
  - `AppContext.BaseDirectory + "../../../"`
  - `Assembly.Location`
  - `Directory.GetCurrentDirectory()` (`MsgReaderTests.cs:18`)
  - sibling projects (`../../../../Office.X.Testing/Assets`)

  All of them break under `--artifacts-path`, and one breaks on Linux (W49). Replace them with one `TestAssets` helper that reads the project directory from an `[AssemblyMetadata("ProjectDir", "$(MSBuildProjectDirectory)")]` that the build writes. It works from any output path and in the Linux container.
- **C4. Shared test support.** These pieces are copied between projects:
  - Gotenberg start-up, about 60 lines, Word and PDF.
  - Container gating and `REGIRA_CONTAINER_REUSE`, in five fixtures. The Mailpit fixture lacks reuse.
  - `OutputSetUp`, `Record`, `TestOutputPath`.
  - Two `Facts` readers: PDF uses PdfPig and an alpha-aware `ImageFacts`; Word uses Docnet, the deprecated backend's engine, and samples a 40×60 grid that ignores alpha.

  Recommendation: shared source files linked into the projects that need them (D4), the PdfPig reader for both, and drop Word's PDF.DocNET reference. In Entities.Web, one `InMemoryEntityHost`, one JSON mapper and one ProblemDetails reader instead of four copies. In Entities.Testing, `StartupValidationHarness.Run(...)` replaces five hand-written hosted-service loops and about 25 inline set-ups.
- **C5. Per-backend pattern.** There are four patterns in Office and Drawing:
  - an abstract base carrying the attributes (best);
  - virtual methods whose `[TestCase]` lists are copied into every backend;
  - extension methods plus hand-listed wrappers;
  - a hand-written duplicate (`QRCodeTestExtensions.cs`).

  Converge on the first. A gap is an override with `Assert.Ignore("why")`, or Word's `[LeavesOut]`. PDF Spire runs 13 "does not implement" cases that load the PDF before they skip (up to 0.3 s each). Check the capability first.
- **C6. Gating.** One pattern per kind:
  - The `Containers` category plus `Assert.Ignore` in `[OneTimeSetUp]`, as MailKit does.
  - Missing secrets skip; today `MollieTests` throws and Office clients fail on a missing `ApiServices:BaseUrl`.
  - `[Platform("Win")]` on the GDI, Spire PDF, SelectPdf and UziGranot fixtures, so a Linux run skips them.
  - The Providers' `Containers` category goes on the PostgreSQL and SQL Server instances only, so the SQLite run stays in the fast loop.
  - `LicenseStatusClientTests` and `WordClientRequestTests` use canned handlers but are tagged `Network`, so the offline run drops them; untag them.
  - MongoDB `RepositoryTests` needs a server on localhost. It has a category of its own, `MongoDb`, which the inner loop in `CONTRIBUTING.md` leaves out. Still open: a Testcontainers MongoDB behind `REGIRA_PROVIDER_TESTS`, as PostgreSQL does.
  - A `License` category on `GotenbergUnitTests`.
- **C7. Parallelism declarations.**
  - CONTRIBUTING wants `Properties/AssemblyInfo.cs` in every project; DAL.MySQL and Media lack it.
  - Stale reasons:
    - Entities.Testing's AssemblyInfo names two `UseUtc` writers where one writes.
    - `DbContextNormalizerTests` is `ParallelScope.None` with no reason.
    - PostgreSQL's comment counts one argument fixture where there are two.
  - Common.Testing mixes `All`, `Self` (the assembly default) and nothing without a reason. Rule: `All` for stateless fixtures, `InstancePerTestCase` plus `All` for per-test state, nothing for remote stores.
- **C8. Lifetimes and temp files.**
  - About 45 Entities tests never dispose their `ServiceProvider` and resolve scoped services from the root. Use `using`, a scope per operation, and `ValidateScopes = true` in the shared helper.
  - Temp folders come in five patterns, including fixed `cwd/assets/zip-*` folders that collide when sessions share `bin`, and temp files with no `finally`. Use `Directory.CreateTempSubdirectory` with cleanup.
  - Excel writes `Output/TestData.xlsx` from two backends that run in parallel, and `countries-output.xlsx` from two tests: give each its own name.
- **C9. Remote fixtures.**
  - Azure re-seeds and empties the shared real container around every test, and is `[NonParallelizable]` for it. Give each fixture its own `regira-test-{guid}` container: seed once, delete it in one call.
  - SSH: done after phase 1, with an SFTP container per fixture.
- **C10. Smaller items.**
  - Expected and actual swapped: `NumberTests.cs:22, 38`, `DictionaryUtilityTests`, `DrawingImageExtensions.cs:50`, `MessageObjectTests.cs:174`, `CourseControllerTests.cs:274`, `PersonControllerTests.cs:447`.
  - `Assert.That(x == y, Is.True)` hides values (about 25 sites).
  - Blocking `.Wait()`/`.Result` in async tests (MongoDB `BackupRestoreTests`).
  - Tests that sit in another package's project:
    - `EntitySaveHelperTests`, `GetRequiredEntityServiceTests` and `CommonWebMiddlewareTests`.
    - The DAL.EFcore UTC tests in Entities.Testing.
  - Shared models borrowed across fixtures (`StartupValidationTests` uses three other fixtures' nested types): move them to `Infrastructure/`.
  - History-style comments ("Finding 5 (review)", "Repro for evaluation B3"): drop them.
  - New fixtures use the guide's example names (Product, Order, Category, `Administrator`, `AppUser`); leave Contoso as it is. Test data should not use a real person's name (MongoDB `RepositoryTests`).

## 5. Performance

Ranked by cost. Seconds are measured (summed test time per class, or wall time where it says "alone"). Counts of hosts, requests and keys come from reading the code. None of these changes weakens an assertion, and several strengthen one.

The table is the plan as written. *Phases 1 and 2* says what was built: P1, P2, P7, P8 and P12 in full, P4, P6 and P9 in part, and P3, P5 and P11 not, each with its reason. P10 and P13 are open.

| # | Change | Cost today | Expected effect |
|---|---|---|---|
| P1 | **Drawing.** `MakeOpaque`/`MakeTransparent` only on inputs with alpha (`img-5/6.png`, `thumbs-up.jpg`, M1's generated image); about 480 px copies of `img-1..4.jpg` (1080×1920) for To_Png, Resize, Crop and Rotate, whose assertions are relative to size. `Add_Text_With_Margin` asserts the padding geometry instead of a third OCR | 47 s for Skia MakeOpaque, 6.6 s for MakeTransparent, about 37 s of OCR in text tests; 122 MB of PNG per run | Drawing alone from 22.6 s to about 12 s; output in MB, not 122 MB. S4 makes the library itself fast |
| P2 | **Word.** Replace `Nested_Documents_Do_Not_Wear_Out_The_Service` (51 builds per backend, guarding a per-instance counter that is now an `AsyncLocal` depth) with a unit test of `NestedDocumentGuard`: 200 sequential enters, depth 101 throws, two flows don't share a count. Keep `A_Template_That_Includes_Itself_Fails` per backend. Drop the duplicate HTML conversion; small in-code documents for `Convert_To` and the page-size tests (`Convert_To(Rtf)` writes 20 MB) | About 23 s of CPU for the wear-out test; large conversions | Word alone from 53 s to about 40–45 s before P10; the Aspose fixture sets the floor |
| P3 | **PDF.** Fold `The_File_Is_A_Pdf` into `Create` and turn the duplicate A4 case into A4 landscape (2 fewer renders per HTML backend); cache `InputFacts` and DOCX facts in a static dictionary (`Merge…` parses six inputs twice); check the backend's capability before loading files; downscaled images for the image cases | Playwright about 4 s per render, 12 renders | Several seconds per HTML backend; the biggest gain is P10 |
| P4 | **Entities.Providers.** One container per provider per assembly, in a `[SetUpFixture]` with lazy start; each fixture keeps its own database name. Pin `mssql/server:2022-latest` to a version | Four containers per run: two SQL Server, about 2 GB RAM each | One SQL Server and one PostgreSQL start fewer; 89 s in the parallel run is mostly SQL Server start under contention |
| P5 | **Entities.Web.** Run `ContosoApiFactory` in a `Testing` environment, with one Development boot test per surface; one host per class for the read-only self-built tests (`ArchivedQueryBindingTests` 12 → 1, `EntityValidatorWebTests` 7 → 1); one instrumented factory instead of 10 derived ones in CourseAttachments; a template database copied per test instead of `EnsureCreated`/`EnsureDeleted`; 5–10 POSTs where an insert is tested, not 100 | About 78 host builds (33 factory, 45 self-built); about 190 SQLite file cycles; about 520 sequential POSTs | Entities.Web alone from 22 s to about 12 s (estimate) |
| P6 | **Web.Security.** The constructor's `WithWebHostBuilder` builds a new host per test, so the class fixture is never shared: set the content root once in the factory and use the fixture's host, clearing `SentEmailStore` per test. `PasswordHasherOptions.IterationCount = 1` in the test startups (hash strength is not under test). Split `IdentityControllerTests` (45 tests per TFM, run in sequence) along its section headers | About 140 host builds per TFM, about 70 full-strength hashes; `IdentityControllerTests` 13.3 s and `RefreshTokenEndpointTests` 11.6 s over both TFMs | Removes most of the suite's wall time; W8 goes with it |
| P7 | **Web.Analytics.** `PageViewWriterTests`: keep one or two timed-flush tests; the others use the shutdown flush (`StopAsync` writes what is queued). Replace `Task.Delay(500)` (`:295`) with start then stop | 11 of its 14 tests wait for the 1 s minimum flush interval: 12.2 s, serial | Web.Analytics from 14.8 s to about 5 s |
| P8 | **Security sleeps.** `JwtAuthenticationTests.cs:58` and `RefreshTokenEndpointTests.cs:88` wait 2.5 s for a token to expire. Mint it already expired with the host's own `JwtTokenOptions` secret (`nbf` and `iat` 10 min back) and remove `TokenLifeSpan`. No source change; no `TimeProvider` | 10 s of test time over both TFMs | 0 s |
| P9 | **Keys and hashes.** One RSA-2048 key per assembly in Licensing.Testing (about 60 generations today), then fixture parallelism with only the five console-capturing tests serial; the same in `LicenseEnforcementTests` (`[SetUp]` → `[OneTimeSetUp]`). Drop the hash cases that vary only the `Secret` both hashers ignore; low iterations in round trips, one test on the default | Licensing's tests 2.5 s in total, mostly key generation; `BCryptNet_Hash_Tests` 8.0 s and `Hash_Tests` 7.6 s (24 cases) | 1–2 s off Licensing; most of the 15.6 s of hashing |
| P10 | **Within-fixture parallelism**, trialled one fixture at a time, each run 5 times: `[Parallelizable(ParallelScope.Children)]` on the browser fixtures first, then the Word backends; `InstancePerTestCase` plus `ParallelScope.All` in Entities.Testing. Remove the stale `[NonParallelizable]` on `UseDefaultsAutoWiringTests` and `ParallelScope.None` on `DbContextNormalizerTests`, and narrow `UtcTimestampTests` to its 6 writer methods | Tests in one fixture run one at a time: Playwright 45 s, Aspose 60 s serial | Estimate: browser fixtures 45 → 15 s, Aspose 60 → 20 s. Unknowns: FreeSpire and SelectPdf thread safety, and the two `< 2 s` timing assertions in `TemplateBlocksTests.cs:262, 521` |
| P11 | **Small items.** `Task.Yield()` instead of `Task.Delay(5)` ×25 (`FsFileProcessorNestingTests.cs:47`); `IsCompleted == false` instead of a 200 ms wait (`BackgroundQueueTests.cs:93`); seed read-only Entities fixtures once (`MultiFieldKeywordSearchTests`, `QuerySortingTests`); in-memory SQLite instead of the 3 temp-file databases; `TimerTests` at 1,000 nodes with a fixed seed (10,000 today, O(n²)); `CollectionTests.Execute_List_In_Chunks` in memory (it reads a 37 KB file 1,000 times) | About 1–3 s each | Small |
| P12 | **Output and attachments.** Word and PDF attach every output and facts file to the result: attach only on failure, from `[TearDown]`. `Assets/Output` stays for people to inspect | 125 MB copied per run with a logger | 0 MB on green runs |
| P13 | **Remote fixtures.** Azure per-fixture container (C9): about 400 requests today, about a third after, and `[NonParallelizable]` goes. MongoDB in a container (C6) removes the 30 s server-selection timeout per test on a machine without MongoDB | Network categories; not in the offline numbers | Faster and safer live runs |

## 6. Library defects found in passing

S1 to S10 (eight found by the review, S9 and S10 in phase 1) are fixed, each with the test that shows it, and shipped in 6.6.1 with a changelog line: the IP and phone-number patterns (S1, S7, S10), GDI and Skia `MakeOpaque`/`MakeTransparent` (S2–S4), the generic type names in `EntityServiceDiagnostics` (S5), `ZipFileService.List` honouring `Recursive` and `Type` (S6), Mapster's `UseMapping<,>()` adding its pair with `ForType` (S8), and the refresh-token race (S9).

## Considered and left out

- **Microsoft.Testing.Platform.** It would save about 1 s of runner start per assembly, mostly overlapped in the parallel run. A solution can't mix VSTest and MTP, so the three xUnit v2 projects would have to move first.
- **One `WebApplicationFactory` for all Entities.Web classes** (`ICollectionFixture`). A collection runs serially, which lengthens the slowest path. Per-class hosts are right; P5 cuts their count instead.
- **A clock (`TimeProvider`) or an `AsyncLocal` override in the packages for tests.** It adds API with no defect behind it. Already-expired tokens (P8) and narrowing the serial tests (P10) get the same speed.
- **A lower `NestedDocumentGuard.MaxDepth` for tests.** It would need a product hook. The 100-level self-inclusion test stays.
- **One browser shared across PDF tests.** The backends launch per call on purpose (no leaked `chrome.exe`). P10 parallelises the calls instead.
- **A mass rename to one naming style, and Contoso to the guide's names.** Churn without a defect (C2, C10).
- **Multi-targeting the single-target projects that test multi-target packages** (Security, Licensing, Hosting, Web.Analytics, GeoIP2, Web.HTML among them). They run `net11.0` only, so the `net8.0` and `net10.0` builds of those packages are untested. This is a real coverage gap, but a separate piece of work. Web.Analytics' test store needs `System.Threading.Lock` replaced before it can take `net8.0`. The `net8.0` half of the gap closes when 7.0 drops `net8.0` ([v7.md](v7.md)).

## Decisions

| # | Question | Recommendation | Where it stands |
|---|---|---|---|
| D1 | The library defects: in this work or apart from it? | Fix S1, S2, S4 and S5 now, each with the test that exposes it. S3, S6 and S7 need a semantics choice; until then, an ignored test that says why and a docs line. Check S8 before deciding | Settled, and further than recommended: the semantics were chosen for S3, S6 and S7 too, and all ten shipped in 6.6.1 |
| D2 | xUnit in the three ASP.NET-hosting projects | Keep it; name all three in CONTRIBUTING and give the rule (xUnit where a project hosts ASP.NET in process). Migrating fixes nothing | Open: `CONTRIBUTING.md` names two |
| D3 | Naming | Sentence style for new and touched tests; no mass rename | Nothing to build; four of the five test files added since are in sentence style |
| D4 | Where shared test support lives (C3, C4) | Linked source files from a `tests/Shared/` folder, included by the projects that need them. That keeps Testcontainers and PdfPig out of `Testing.Library`, which the Entities suites share. Alternative: a small `Testing.Support` project | Open |
| D5 | Within-fixture parallelism (P10) | Trial it fixture by fixture with repeated runs; keep it only where five runs stay green | Open |
| D6 | Output files | Keep writing them (P1 and P2 shrink them); attach only on failure (P12) | Settled: built in phase 2 |

## Steps

1. **Wrong tests (W1–W57) — done.** One commit per area. Prove each fix by running it against a broken copy of the source in a scratch snapshot. Tests that turn red on a real defect (S2, S3, possibly the vCard 4.0 TEL type) follow D1. Run the IO, Common and TreeList path fixes (W49) on Linux too (the `mcr.microsoft.com/dotnet/sdk:10.0` container).
2. **Speed without changing an assertion (P1–P9, P11, P12) — done as easy wins.** Measure each project before and after, alone and in the parallel run.
3. **Measurable results (M1–M10).** With the typed `SortBy` case W22 left open, and `EntityRefusalTests` under M3.
4. **Useless tests and consistency (U1–U9, C1–C10)**, including the shared support (D4) and the CONTRIBUTING update (D2, C7).
5. **Parallelism trials (P10)**, with one container per provider per assembly (the part of P4 phase 2 skipped), then a final measurement of the full run, `net11.0` legs included, recorded on this page.
6. **The tests added since 6.6.1.** Read them under the *Wrong* lens, each suspect proven on a mutant as in step 1.

Each step is safe to commit on its own. The test projects ship nothing, so no `<Version>` bump or CHANGELOG line is needed. The exceptions are the S fixes and any `src/` change a test needs, such as the internal `ToDocument` that W28 suggests.

## Risks

- **Phase 1 may turn tests red** on behaviour that consumers rely on (S3, S6, S7). D1 keeps those as documented gaps until decided. As it went, all three were decided and shipped in 6.6.1 as behaviour changes, each with a changelog line.
- **P10 can bring flaky tests.** Vendor libraries' thread safety is unknown. The trial runs each fixture 5 times, and any fixture that flakes goes back to serial with a note.
- **P5 and P6 change how the test hosts start.** One Development boot test per surface keeps startup validation and the OpenAPI wiring covered. Phase 2 skipped both restructurings for this reason.
- **The findings age.** Sections 2 to 4 describe the tree of 2026-10-23. A file that grew since may hold a second copy of a pattern they name, as `EntityRefusalTests` does for M3, so each step starts by searching for its pattern, not by walking its list.

## Phases 1 and 2

Phase 1 (W1–W57) and phase 2 (the speed items) were built in October 2026 and shipped squashed in *Release 6.6.1* (`bd1adef`). Both changed only `tests/`, apart from the S fixes.

- **Phase 1** ended with a green offline run (4,671 passed, 42 skipped), and the path fixes also ran on Linux. The tests ignored on a defect run again now that S1–S10 are fixed, except PaddleOCR's `Read_Dutch`: for `nl`, `Read` picks LatinV5, which reads "wil ik" as "wilik".
- **Phase 2** was narrowed to easy wins: nothing that restructures hosts, containers or fixtures, and nothing that lowers what a test checks. Each changed mechanism ran beside the old test against the same mutants. The full offline run stayed green at 4,775 tests. Machine time dropped by 16 s and TRX output from 125 MB to 7.8 MB. The parallel run did not get faster (about 115 s): its length is set by the PDF renders, the SQL Server containers and Word.

| P | Outcome |
|---|---|
| P1 | Done: 480-pixel copies of `img-1..4.jpg` for the Drawing operations; `Add_Text_With_Margin` checks geometry instead of a third OCR |
| P2 | Done differently: one build of 101 nested documents per Word backend, plus `NestedDocumentGuardTests`. No small in-code documents for `Convert_To` and the page-size tests: `template.docx`'s pictures and tables are what those conversions carry |
| P3 | Skipped. The PDF time is set by the Playwright fixture's serial renders; the other items save under 2 s of CPU each |
| P4 | In part: the SQL Server image is pinned by digest. One container per provider per assembly is left for step 5; it needs a `[SetUpFixture]` and per-fixture database names |
| P5 | Skipped. The insert tests' 100 items catch any page cap under 100; the rest restructures the hosts |
| P6 | In part: `PasswordHasherOptions.IterationCount = 1` in the Web.Security startups. Sharing the class fixture's host and splitting `IdentityControllerTests` were skipped |
| P7 | Done: the Web.Analytics tests use the shutdown flush after waiting for the loop's first scope |
| P8 | Done: `ExpiredTokens.Of` re-signs a host-issued token as expired; `TokenLifeSpan` is gone |
| P9 | In part: one RSA key per Licensing fixture, and PBKDF2 round trips at 1,000 iterations with one test at the default. Parallel Licensing fixtures were skipped (the static `TestPublicKey` and the console capture) |
| P11 | Skipped. Each item costs under a second, and two would weaken a check |
| P12 | Done: Word and PDF attach their outputs only when a test fails |

**Left open from phases 1 and 2.**

- W22: the typed `SortBy((q, sortBy) => …)` is never asserted. A missing case for M9.
- W44: the licensed Syncfusion path has not run (no licence key).
- W48 and W50: the new scenarios are not wired into the Azure and GitHub fixtures (`Network`).

**Found in passing, not changed.**

- `SymmetricEncrypter.Encrypt/Decrypt(text, secret)` derive the key into the instance's default key arrays, so a call with an explicit secret changes the key that later calls without one use. The class is obsolete.
- PaddleOCR's `OcrResult.Language` is the detection model's type name for every language.
- `GdiDrawPositionTests.Build_Images` and `GdiImageBuilderTests.Build_Images` (U1's duplicate pair) write the same output file in parallel, and collided once with an `IOException`.
- The culture search matches display and native names, which follow the server's UI culture, so an app's `Q` search depends on that culture. A docs line, not a test fix.
- A LocalDB timeout under load: in one of six parallel runs, `BackupRestoreTests`' `OneTimeSetUp` hit SqlClient's 30 s command timeout.
- On .NET 10 and later, a `BackgroundService` stopped before `ExecuteAsync` starts never runs it, so `PageViewWriter` loses the page views queued as a host stops at once.
- Two access tokens issued in the same second for the same claims are byte-identical: `JwtTokenHelper` writes no `jti`.
- Aspose in evaluation mode cuts a document off after about 200 paragraphs, so a scenario on a long document cannot check its end there.
<!-- {% endraw %} -->

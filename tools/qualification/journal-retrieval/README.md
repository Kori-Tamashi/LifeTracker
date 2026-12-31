# Core journal retrieval probe

Developer qualification tool; excluded from the product tree. Uses a disposable
synthetic SQLite profile and the real Journal repository with a local encoder.
It is not part of the unit/integration test suites or their coverage denominators.

Run from a clean committed repository root. The report path must not exist.
The corpus must follow the existing retrieval fixture format and contain only
synthetic data; expected/forbidden values are fixture candidate labels.

```sh
export DirectoryBuildPropsPath="$PWD/configs/dotnet/Directory.Build.props"
export DirectoryPackagesPropsPath="$PWD/configs/dotnet/Directory.Packages.props"
dotnet restore tools/qualification/journal-retrieval/JournalRetrievalProbe.csproj --locked-mode
dotnet build tools/qualification/journal-retrieval/JournalRetrievalProbe.csproj --no-restore
```

Start `tools/journal_embedding_server.py --model <verified-model-directory>`
in a separate process. Set the same random
`LIFETRACKER_EXPERIMENTAL_JOURNAL_ENCODER_TOKEN` in both processes without
printing or committing it. The encoder verifies the pinned weight/tokenizer
hashes and prints its loopback port. Then invoke:

```sh
dotnet tools/qualification/journal-retrieval/bin/Debug/net10.0/JournalRetrievalProbe.dll \
  <synthetic-corpus.json> <encoder-port> <new-report.json>
```

Exit 0 means the corpus recall/isolation checks passed; exit 1 means a failed
qualification. Startup/input failures may terminate before producing a report.
Query failures remain explicit rows and fail the overall result. Queries without
expected sources do not improve mean recall; forbidden sources always fail.
Existing reports are never replaced. Stop the encoder after measurement.

The report records source commit/tree, corpus hash and each query result/time.
Record model/environment versions, startup time and sampled process resources
separately, as in the checked-in research reports. These lookup measurements do
not qualify full model replies, voice latency, independent quality or a release.

An optional fourth argument supplies the loopback reply-model port. After lookup
measurement the probe closes its SQLite writer, starts the real LocalApiHost,
and submits two fresh messages with the first corpus query having expected
sources and no person restriction. The host has a fresh vector cache; both model
processes are already running. Timings include message creation and reply HTTP.
The report retains synthetic responses, expected quotes and transport status.
QualityVerified remains false until a separate evidence review; transport success
is not answer-quality or release acceptance. HTTP failures fail the overall run.

HTTP mode requires an explicit `subject` on every corpus entry, either `Owner`
or `OtherPerson`. Missing/unknown annotations are rejected before model calls;
null `person` never implies Owner. Historical lookup-only corpora may omit this
field and retain their legacy OtherPerson import solely for retrieval regression.
The report distinguishes `explicit` from `legacy-retrieval-only` annotations.

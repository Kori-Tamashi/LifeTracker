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

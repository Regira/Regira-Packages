# Entities.DependencyInjection.Testing

NUnit tests for [Entities.DependencyInjection](../../src/Entities.DependencyInjection/README.md), the `UseEntities()` /
`For<>()` registration API of [Regira Entities](../../src/Common.Entities/README.md). They assert on the services each
`For<>()` overload (one to five type parameters) registers, on attachment, query and paging options, and on license
reporting: no registration count or key state throws, and each key state gets its log level per environment and its
health status.

## Running

```bash
dotnet test tests/Entities.DependencyInjection.Testing
```

No external requirements. `LicenseReportingTests` sets the process-wide `LicenseValidator.TestPublicKey` and is
marked `[NonParallelizable]`.

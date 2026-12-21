# .NET Support Strategy

## Target Framework Policy

### NuGet Packages (Libraries)
- **Target Frameworks:** `net10.0;net11.0`
- **Projects:**
  - `XtremeIdiots.Portal.Integrations.Servers.Abstractions.V1`
  - `XtremeIdiots.Portal.Integrations.Servers.Api.Client.V1`
  - `XtremeIdiots.Portal.Integrations.Servers.Api.Client.Testing`

Packages support .NET 10 and .NET 11 consumers. .NET 9 is no longer targeted.

### Web Applications
- **Target Framework:** `net11.0`
- **Projects:**
  - `XtremeIdiots.Portal.Integrations.Servers.Api.V1`

The API is deployed on .NET 11.

### Test Projects
- **Library test frameworks:** `net10.0;net11.0`
- **API and integration test framework:** `net11.0`

Package tests verify both supported target frameworks; API tests run against the deployed runtime target.

## Dependency Management

### Package Update Policy
- **Minor/Patch versions:** Automatically updated via Dependabot
- **Major versions:** Manual review required
- **Compatibility:** Dependencies must be compatible with .NET 10 and .NET 11 consumers

### Current Approach
- No conditional package references based on target framework
- Single dependency version for all target frameworks
- Packages use versions compatible with both .NET 10 and .NET 11

## CI/CD Integration

### Build & Test
GitHub Actions workflows install the .NET 10 and .NET 11 SDKs:
```yaml
dotnet-version: |
  10.0.x
  11.0.x
```

This ensures package compatibility and runtime behavior verification across both versions.

### Dependabot Configuration
```yaml
ignore:
  - dependency-name: "*"
    update-types: ["version-update:semver-major"]
```

Major version updates require manual review to assess breaking changes and compatibility impact.

`global.json` pins the repository SDK to .NET 11.0.101 for local development and tooling.

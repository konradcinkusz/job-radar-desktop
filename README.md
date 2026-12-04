# Kariera (job-radar-desktop)

A Windows desktop application for people looking for a job in Poland, in any occupation: an interview, a profile built from approved facts, career directions, CVs and letters per direction and per offer, offers evaluated against the user's criteria, an application tracker. Data lives on the user's computer (encrypted); AI is reached only through a proxy that calls the Anthropic API (`src/Kariera.Proxy`, deployed on Fly.io). Licensing is mocked in this version.

Start with [`AGENTS.md`](AGENTS.md), [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md), [`docs/MODULES.md`](docs/MODULES.md) and the approved plan [`docs/PLAN.pl.md`](docs/PLAN.pl.md).

```bash
scripts/verify.sh          # build (warnings are errors) and test
```

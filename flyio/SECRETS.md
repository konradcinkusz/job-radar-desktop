# Secrets for kariera-proxy-prod

Set with `fly secrets set NAME=value -a kariera-proxy-prod`. Never put values in files or the repository.

| Secret | Required | Purpose |
|---|---|---|
| `ANTHROPIC_API_KEY` | yes | provider key used for the Messages API call |

All other settings are non-secret and live in `[env]` of `kariera-proxy.fly.toml`.

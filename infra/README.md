# Deploying Pitchdex to AWS

Two environments, each in its own AWS account, built from the same Terraform module.

|  | test | production |
|---|---|---|
| Address | `staging.pitchdex.ai` | `www.pitchdex.ai` (the bare `pitchdex.ai` redirects there) |
| Backend's private name | `backend-staging.pitchdex.ai` | `backend.pitchdex.ai` |
| ASP.NET environment | `Staging` | `Production` |
| Messaging | Practice mode: nothing reaches real people | Unipile |
| Background sending | Inside the single API container | Its own container |
| Database | Small, one zone | Larger, with a standby, protected from deletion |
| Deploys | Every push to `main` | Run the Deploy workflow by hand |

```
visitor -> CloudFront -> S3                         (the landing page and the web app)
                      -> /api/* -> private load balancer -> API containers -> Postgres
                                                           worker container -> Unipile, Postgres
```

The load balancer has no public address. CloudFront reaches it through a VPC origin, inside AWS's
network, so the backend's name never needs a DNS record pointing at it.

DNS for `pitchdex.ai` is at Cloudflare, which is also its registrar. Set every record below to
**DNS only** (grey cloud): if Cloudflare proxies them, it sits in front of CloudFront and HTTPS
breaks.

## First-time setup (once per environment)

Do test first. You need a current AWS CLI signed in to that environment's account, Terraform 1.10
or later, and access to the DNS for `pitchdex.ai`. Terraform asks for `alert_email`; to avoid
retyping it, put it in a `terraform.tfvars` file beside `main.tf`, which Git ignores.

### 1. Create Terraform's state bucket

```bash
cd infra/bootstrap
terraform init
terraform workspace new test    # production for the production account
terraform apply
```

Note the `state_bucket` output. This stack's local state files are ignored by Git and only
describe that one bucket. Each account gets its own workspace because the state stays on your
machine: without one, the production run would find the test account's bucket in it and fail.

### 2. Create the certificates and read the DNS records

Certificates need DNS records before anything else can finish, so they come first.

```bash
cd infra/environments/test
terraform init -backend-config="bucket=<state_bucket>"
terraform apply -target=module.environment.aws_acm_certificate.web -target=module.environment.aws_acm_certificate.backend -target=module.environment.aws_sesv2_email_identity.domain
terraform output first_dns_records
```

In PowerShell, put each `-target=...` in single quotes, or PowerShell splits it at the dots.

Add those records to your DNS. None of them affect a site that's already live, including the
current Vercel site. Terraform warns that a partial apply is unusual: that's expected for this one
step.

### 3. Create everything else

```bash
terraform apply
terraform output dns_records
terraform output github_variables
```

Terraform waits here until AWS sees the certificate records. The VPC origin takes up to 15
minutes more. For test, add the `dns_records` now. **For production, leave them until launch
day (below): adding them is what moves `www.pitchdex.ai` and `pitchdex.ai` away from Vercel.**

AWS emails `alert_email` a link to confirm alarm notifications.

The first deploy hasn't happened yet, so the API service can't start: its image doesn't exist.
That's expected.

### 4. Production only: add the Unipile key

Use a Service API Key from Unipile's V2 dashboard. Keys expire and can't be extended, so note
the date and swap in a new one before then.

```bash
aws secretsmanager put-secret-value --secret-id "$(terraform output -raw unipile_api_key_secret)" --secret-string "<your key>"
```

Run it from a terminal you trust, since the key lands in your shell history otherwise. It's never
in Terraform or Git.

### 5. Set up GitHub

In the repository's **Settings > Environments**, create `test` and `production`. On each, add the
variables from `terraform output github_variables`. To require a second person's approval for
production, add required reviewers there. GitHub only offers that on private repositories with a
paid plan.

### 6. Ask AWS to let SES email anyone

New accounts can only email verified addresses. In the SES console, request production access for
the production account. Test can stay limited: verify the addresses you test with.

### 7. Deploy

Push to `main` for test, or run **Actions > Deploy** and choose an environment. A deploy:

1. Runs the build and lint checks.
2. Builds and pushes the API image.
3. Runs `migrate` as a one-off container. If it fails, nothing else happens.
4. Rolls out the API and worker, rolling back by itself if the new containers don't become healthy.
5. Uploads the web app.

## Launch day (production only)

Until now `pitchdex.ai` and `www.pitchdex.ai` still point at Vercel, and the old app is still at
`app.pitchdex.ai`. Do these in order, so the site is never down:

1. Deploy production and try it on CloudFront's own `*.cloudfront.net` address, which
   `terraform output dns_records` shows. Emails and the Unipile and Calendly sign-ins link to
   `www.pitchdex.ai`, so try those after step 3.
2. In Cloudflare, replace the Vercel records for `pitchdex.ai` and `www.pitchdex.ai` with the
   `dns_records` CNAMEs, DNS only. Cloudflare allows a CNAME on the bare domain: it flattens it.
3. Check `https://www.pitchdex.ai`, and that `https://pitchdex.ai` redirects there.
4. In Vercel, remove both domains from the project, then delete the project.
5. Turn off the old app. `app.pitchdex.ai` and `testapp.pitchdex.ai` are proxied records for EC2
   servers in Ohio (us-east-2), named "Open Circles (Production)" and "Open Circles (Staging)".
   Delete both records in Cloudflare, then stop the servers. Its data is in Supabase, and nothing
   here moves it.

## Unipile webhook (production only)

Unipile calls `https://www.pitchdex.ai/api/integrations/unipile/webhook` with new emails, new
LinkedIn messages and account status changes for every connected account. Without it, replies
arrive only through the background check, every 2 minutes for mailboxes and every 20 for
LinkedIn. Use the public `www` address: `backend.pitchdex.ai` has no public DNS record, and the
bare `pitchdex.ai` redirects, which a webhook doesn't follow.

Do these in order, once, after a deploy that includes the webhook endpoint:

1. Create the box for the secret: `terraform apply` (it adds `unipile-webhook-secret`, still
   empty, and changes nothing that's running).
2. Register the webhook from a terminal you trust, with the production Unipile key. Don't run it
   as an ECS task: it prints the signing secret, and a task's output goes to CloudWatch.

   ```bash
   cd api
   export Messaging__UnipileApiKey="$(aws secretsmanager get-secret-value --secret-id pitchdex-production/unipile-api-key --query SecretString --output text)"
   dotnet run --project src/Pitchdex.Api -- register-webhook https://www.pitchdex.ai/api/integrations/unipile/webhook
   unset Messaging__UnipileApiKey
   ```

   It registers one endpoint for every account (accounts connected later are included), or keeps
   the one already registered for that address, and prints its id and signing secret.
3. Store the secret: `aws secretsmanager put-secret-value --secret-id "$(terraform output -raw unipile_webhook_secret)" --secret-string "<secret>"`.
4. Set `unipile_webhook = true` in `environments/production/main.tf`, `terraform apply`, then
   run the Deploy workflow. The API's log then says replies arrive by webhook.
5. Check it: in Unipile's dashboard, the webhook's delivery log should show 200 answers. A reply
   to a campaign email should show in the Inbox within seconds.

To turn it off, set `unipile_webhook = false`, apply and deploy: the endpoint answers 404, and
the background check goes back to every 2 and 20 minutes. Delete the endpoint in Unipile's
dashboard too, or it keeps calling.

## Loading investors

Explore is empty until investors are imported, and the survey skips its round, industry and
location questions until then. The file uses the same columns as `data/sample-investors.csv`.
Investors are matched by email, so importing again updates them and never removes anyone.

```bash
aws s3 cp investors.csv "s3://$(terraform output -raw imports_bucket)/investors.csv"
network=$(aws ecs describe-services --cluster pitchdex-test --services api --query 'services[0].networkConfiguration' --output json)
aws ecs run-task --cluster pitchdex-test --launch-type FARGATE --task-definition pitchdex-test-api \
  --network-configuration "$network" \
  --overrides '{"containerOverrides":[{"name":"api","command":["import-investors","s3://<imports_bucket>/investors.csv"]}]}'
```

The image's entrypoint is already `dotnet Pitchdex.Api.dll`, so the command is only what comes
after it.

The result is in CloudWatch, in the `/ecs/pitchdex-test` log group. Use `pitchdex-production` for
production. Uploaded files are deleted automatically after 30 days.

## Good to know

- **Secrets** live in Secrets Manager, and the encryption keys for cookies and saved tokens in
  Parameter Store. Losing the Parameter Store keys signs everyone out and makes saved Calendly
  tokens unreadable, so don't delete `/pitchdex-<environment>/data-protection`.
- **More than one worker is safe.** Each workspace's background work is locked in Postgres, and
  each due campaign step is claimed before it's sent, so two workers never send the same step.
  The worker service still stops the old container before starting a new one, so sending pauses
  briefly during a deploy. Overlapping them, or running a second worker, is safe only once every
  running container has this locking.
- **Migrations run while the old version is still up.** Old code briefly runs against the new
  database, so a migration that renames or drops a column can cause errors until the rollout ends.
- **Local development is unchanged.** None of this applies when `ASPNETCORE_ENVIRONMENT` is
  `Development`.
- **Costs** are roughly $120-170 a month for production and $50-70 for test. These are estimates:
  check the AWS bill after the first month.

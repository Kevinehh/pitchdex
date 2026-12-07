# Containers read these when they start; they never go in the image or in Git. Terraform's state
# holds the generated ones, which is why its bucket is private and encrypted.

resource "aws_secretsmanager_secret" "connection_string" {
  name                    = "${local.prefix}/connection-string"
  recovery_window_in_days = 7
}

resource "aws_secretsmanager_secret_version" "connection_string" {
  secret_id     = aws_secretsmanager_secret.connection_string.id
  secret_string = "Host=${aws_db_instance.main.address};Port=${aws_db_instance.main.port};Database=pitchdex;Username=pitchdex;Password=${random_password.database.result};SSL Mode=Require"
}

# Terraform only makes the empty box. The key goes in with the AWS CLI (see infra/README.md),
# so it never lands in Terraform's files.
resource "aws_secretsmanager_secret" "unipile_api_key" {
  count                   = var.uses_unipile ? 1 : 0
  name                    = "${local.prefix}/unipile-api-key"
  recovery_window_in_days = 7
}

# The signing secret of the webhook Unipile calls with new messages and account changes. Unipile
# makes it when the webhook is registered (see infra/README.md); it goes in with the AWS CLI too.
resource "aws_secretsmanager_secret" "unipile_webhook_secret" {
  count                   = var.uses_unipile ? 1 : 0
  name                    = "${local.prefix}/unipile-webhook-secret"
  recovery_window_in_days = 7
}

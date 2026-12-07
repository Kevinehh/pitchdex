variable "name" {
  description = "The environment's short name, used in every resource name: test or production."
  type        = string
}

variable "aspnet_environment" {
  description = "ASP.NET's environment name. Staging allows practice mode; Production requires Unipile."
  type        = string

  validation {
    condition     = contains(["Staging", "Production"], var.aspnet_environment)
    error_message = "Use Staging or Production."
  }
}

variable "domain_name" {
  description = "The address founders use, such as www.pitchdex.ai."
  type        = string
}

variable "redirect_domain_names" {
  description = "Other addresses that send visitors on to domain_name, such as the bare pitchdex.ai."
  type        = list(string)
  default     = []
}

variable "backend_domain_name" {
  description = <<-EOT
    The API's private name, such as backend.pitchdex.ai. The load balancer has no public address,
    and nothing looks this name up: it's only what CloudFront checks the load balancer's HTTPS
    certificate against.
  EOT
  type        = string
}

variable "email_domain" {
  description = "The domain password reset emails come from. SES verifies it through DNS records."
  type        = string
}

variable "email_from" {
  description = "The address password reset emails come from."
  type        = string
}

variable "alert_email" {
  description = "Who hears about alarms. AWS emails a confirmation link first."
  type        = string
}

variable "uses_unipile" {
  description = "Whether real messaging is on. Off means practice mode, which only Staging allows."
  type        = bool
  default     = false
}

variable "unipile_webhook" {
  description = <<-EOT
    Whether the containers get the Unipile webhook's signing secret, which turns the webhook on.
    Turn it on only once that secret has a value: ECS can't start a container whose secret is
    empty, so a deploy before then would fail.
  EOT
  type        = bool
  default     = false
}

variable "github_repository" {
  description = <<-EOT
    The repository allowed to deploy here, exactly as GitHub names it in its sign-in tokens. With
    immutable subjects that's owner@id/name@id, which a deleted and re-created repository can't
    match; `gh api repos/OWNER/NAME/actions/oidc/customization/sub` shows it as sub_claim_prefix.
    Otherwise it's owner/name.
  EOT
  type        = string
}

variable "vpc_cidr" {
  description = "The network's address range."
  type        = string
  default     = "10.0.0.0/16"
}

variable "task_cpu" {
  description = "CPU for each container, in 1024ths of a vCPU."
  type        = number
  default     = 256
}

variable "task_memory" {
  description = "Memory for each container, in MB."
  type        = number
  default     = 512
}

variable "api_desired_count" {
  description = "How many API containers to run."
  type        = number
  default     = 1
}

variable "separate_worker" {
  description = <<-EOT
    Whether background sending runs in its own container. Practice mode keeps its pretend
    replies in memory, so with practice mode the API has to run the workers itself, in a
    single container.
  EOT
  type        = bool
  default     = true
}

variable "db_instance_class" {
  description = "The database server's size."
  type        = string
  default     = "db.t4g.micro"
}

variable "db_multi_az" {
  description = "Keep a standby database in a second zone, ready to take over."
  type        = bool
  default     = false
}

variable "db_backup_days" {
  description = "How many days of automatic database backups to keep."
  type        = number
  default     = 7
}

variable "protect_data" {
  description = "Refuse to delete the database, and take a final snapshot if it's ever removed."
  type        = bool
  default     = false
}

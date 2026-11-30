variable "env" {
  description = "Environment these identities serve"
  type        = string

  validation {
    condition     = contains(["dev", "prod"], var.env)
    error_message = "Must be dev or prod."
  }
}

variable "resource_group_name" {
  description = "Resource group that holds the identities"
  type        = string
}

variable "service_name" {
  description = "Service name in the identity names when multiple services share the environment"
  type        = string
  default     = null
}

variable "location" {
  description = "Azure region"
  type        = string
}

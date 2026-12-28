terraform {
  required_version = ">= 1.6"

  required_providers {
    docker = {
      source  = "kreuzwerker/docker"
      version = "~> 3.0"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.6"
    }
  }
}

# The Docker engine to deploy to. Empty: DOCKER_HOST, else the default socket (unix:///var/run/docker.sock on Linux,
# npipe:////./pipe/docker_engine on Windows). For podman on Windows see infra/deploy-local.ps1.
provider "docker" {
  host = var.docker_host != "" ? var.docker_host : null
}

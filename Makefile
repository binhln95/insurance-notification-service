# Shortcuts for the local Docker stack. Run `make` or `make help` to list them.
# Read the same .env as docker compose, when there is one.
-include .env
export

COMPOSE := docker compose
DB_USER ?= $(or $(POSTGRES_USER),postgres)
DB_NAME ?= $(or $(POSTGRES_DB),notification)
GATEWAY_DIR ?= ../insurance-graphql-gateway

.DEFAULT_GOAL := help
.PHONY: help env network up deps run down restart rebuild logs logs-db logs-aws ps psql publish emails feedback reset-db clean test migration gateway-sync

help: ## List the commands
	@grep -E '^[a-zA-Z0-9_-]+:.*?## ' $(MAKEFILE_LIST) | awk 'BEGIN {FS = ":.*?## "}; {printf "  \033[36m%-13s\033[0m %s\n", $$1, $$2}'

env: ## Create .env from .env.example (keeps an existing .env)
	@test -f .env && echo ".env already exists" || (cp .env.example .env && echo "created .env")

network: ## Create the shared docker network used with the GraphQL gateway (once)
	@docker network inspect insurance-platform >/dev/null 2>&1 || docker network create insurance-platform

up: network ## Build and start API + database + LocalStack in the background
	$(COMPOSE) up -d --build
	@echo "API: http://localhost:$${NOTIFICATION_API_PORT:-5009}/graphql   DB: localhost:$${NOTIFICATION_DB_PORT:-15439}   AWS: localhost:$${LOCALSTACK_PORT:-4571}"

deps: network ## Start only the database and LocalStack (then F5 / make run)
	$(COMPOSE) up -d notification-db localstack

run: deps ## Run the API from source against the compose database and LocalStack
	DOTNET_ROLL_FORWARD=Major dotnet run --project src/NotificationService.Api

down: ## Stop and remove the containers (data is kept)
	$(COMPOSE) down

restart: ## Restart the API container (no rebuild)
	$(COMPOSE) restart notification-api

rebuild: ## Rebuild the API image from scratch and restart it
	$(COMPOSE) build --no-cache notification-api
	$(COMPOSE) up -d notification-api

logs: ## Follow the API logs
	$(COMPOSE) logs -f notification-api

logs-db: ## Follow the database logs
	$(COMPOSE) logs -f notification-db

logs-aws: ## Follow the LocalStack logs
	$(COMPOSE) logs -f localstack

ps: ## Show container status and health
	$(COMPOSE) ps

psql: ## Open psql in the database container
	$(COMPOSE) exec notification-db psql -U $(DB_USER) -d $(DB_NAME)

publish: ## Play a producer: make publish SOURCE=claims TYPE=ClaimApproved TENANT=<id> DATA='{"customerId":"..."}'
	@./scripts/publish-event.sh "$(SOURCE)" "$(TYPE)" "$(or $(TENANT),00000000-0000-0000-0000-00000000d001)" '$(DATA)'

emails: ## Show the e-mails sent through LocalStack SES (CLEAR=1 forgets them)
	@./scripts/read-emails.sh

feedback: ## Play SES: make feedback MESSAGE=<providerMessageId> [KIND=Delivery|Bounce|Complaint]
	@./scripts/ses-feedback.sh "$(MESSAGE)" "$(or $(KIND),Delivery)"

reset-db: ## DELETE all local notification data, then start fresh (migrations re-run)
	@read -p "Delete all local notification data? [y/N] " ans && [ "$$ans" = "y" ]
	$(COMPOSE) down -v
	$(COMPOSE) up -d --build

clean: ## Stop everything and delete the volume and the local image
	$(COMPOSE) down -v --rmi local

test: ## Run unit, integration and architecture tests (Docker must be running)
	DOTNET_ROLL_FORWARD=Major dotnet test

migration: ## Add an EF Core migration: make migration NAME=AddSomething
	ASPNETCORE_ENVIRONMENT=Development DOTNET_ROLL_FORWARD=Major dotnet ef migrations add $(NAME) -p src/NotificationService.Infrastructure -s src/NotificationService.Api -o Persistence/Migrations

gateway-sync: ## Snapshot this running API's schema into the gateway and recompose the supergraph
	$(MAKE) -C $(GATEWAY_DIR) introspect-notification compose

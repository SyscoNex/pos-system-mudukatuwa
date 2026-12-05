# Database

The application schema is built from [versioned migrations](migrations/). The API embeds them and records their checksums. Execute migrations separately on an explicitly approved target using the migration identity. The API runtime uses a separate account. See the [deployment guide](../docs/11_DEPLOYMENT_AND_OPERATIONS.md).

The local project uses MySQL 8.4 and the `conex360_auth_review` schema. See [Workbench access](../docs/LOCAL_MYSQL_WORKBENCH.md).

[01_schema.sql](reference/01_schema.sql) is the frozen historical enterprise schema. Preserve it as reference and use the migrations to initialize the current application schema.

using './main.bicep'

param appName = 'shorty'
param appServiceSku = 'B1'

// Secrets come from environment variables so they are never committed:
//   export SQL_ADMIN_PASSWORD='...'  IP_HASH_SALT="$(openssl rand -base64 32)"
param sqlAdminPassword = readEnvironmentVariable('SQL_ADMIN_PASSWORD')
param ipHashSalt = readEnvironmentVariable('IP_HASH_SALT')

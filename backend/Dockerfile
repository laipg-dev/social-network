# syntax=docker/dockerfile:1
# Build context: backend/ (set Railway Root Directory to "backend").

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first, copying only project files, so the layer is cached.
COPY src/SocialNetwork.Domain/SocialNetwork.Domain.csproj src/SocialNetwork.Domain/
COPY src/SocialNetwork.Application/SocialNetwork.Application.csproj src/SocialNetwork.Application/
COPY src/SocialNetwork.Infrastructure/SocialNetwork.Infrastructure.csproj src/SocialNetwork.Infrastructure/
COPY src/SocialNetwork.Api/SocialNetwork.Api.csproj src/SocialNetwork.Api/
RUN dotnet restore src/SocialNetwork.Api/SocialNetwork.Api.csproj

COPY src/ src/
RUN dotnet publish src/SocialNetwork.Api/SocialNetwork.Api.csproj \
    -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0 \
    DOTNET_EnableDiagnostics=0

# No EXPOSE / no ASPNETCORE_URLS: Program.cs binds http://0.0.0.0:$PORT from Railway's PORT.
ENTRYPOINT ["dotnet", "SocialNetwork.Api.dll"]

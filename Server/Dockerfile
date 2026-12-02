FROM mcr.microsoft.com/dotnet/sdk:8.0@sha256:6ba9644da07bb5b560a402acec9ca38711a0762969f1b61da261df5c9f6f85da AS build
WORKDIR /src
COPY NuGet.Config .
COPY Server/Server.csproj Server/
RUN dotnet restore Server/Server.csproj -p:NuGetAudit=false
COPY Server/ Server/
COPY docs/schema.sql docs/schema.sql
RUN dotnet publish Server/Server.csproj -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/runtime:8.0@sha256:67e16b7d568208713e05db7f7bcc81827679a636222160bf57bb148acd23622e
WORKDIR /app
COPY --from=build /out .
EXPOSE 5009
ENTRYPOINT ["dotnet", "Server.dll"]

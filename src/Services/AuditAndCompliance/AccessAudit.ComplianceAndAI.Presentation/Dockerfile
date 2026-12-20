# Build context: repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props ./
COPY src/Services/AuditAndCompliance/ src/Services/AuditAndCompliance/
RUN dotnet publish src/Services/AuditAndCompliance/AccessAudit.ComplianceAndAI.Presentation \
    -c Release -o /app -p:UseAppHost=false -p:RestoreLockedMode=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "AccessAudit.AuditAndCompliance.Presentation.dll"]

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Procurement.Api/Procurement.Api.csproj Procurement.Api/
COPY Procurement.Application/Procurement.Application.csproj Procurement.Application/
COPY Procurement.Domain/Procurement.Domain.csproj Procurement.Domain/
COPY Procurement.Infrastructure/Procurement.Infrastructure.csproj Procurement.Infrastructure/
RUN dotnet restore Procurement.Api/Procurement.Api.csproj
COPY . .
RUN dotnet publish Procurement.Api/Procurement.Api.csproj --no-restore -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 ConnectionStrings__ProcurementDb="Data Source=/app/data/procurement.db"
COPY --from=build /out ./
RUN mkdir -p /app/data && chown app:app /app/data
USER $APP_UID
ENV HOME=/app/data
EXPOSE 8080
ENTRYPOINT ["dotnet", "Procurement.Api.dll"]

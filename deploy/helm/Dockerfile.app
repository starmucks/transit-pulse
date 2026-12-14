FROM mcr.microsoft.com/dotnet/aspnet:10.0
COPY . /app/
USER $APP_UID

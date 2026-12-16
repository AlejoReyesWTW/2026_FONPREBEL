---
title: Contexto del sistema (C4 nivel 1)
owner: TBD
sources:
  - src/FonPrebel/**
  - tools/**
verified: 07804d0
status: current
---

# Contexto del sistema (C4 nivel 1)

Aplicativo de escritorio para **Fon Prebel** que automatiza el procesamiento mensual de pólizas de jubilados en una sola máquina, operada por un analista: lee el Consolidado 1 (la BASE) y completa en el Consolidado 2 (la PLANILLA) las columnas `CUOTA MENSUAL` y `TOTAL MENSUAL POLIZA`, genera una cuenta de cobro en PDF por jubilado cifrada con su cédula, envía los PDFs por correo usando Microsoft Edge con Outlook web y entrega un informe en Excel de quiénes fueron notificados (`Specs/especificacion-fon-prebel.md:17-27`; `Specs/especificacion-fon-prebel.md:43-58`). El recorrido está dividido en cinco fases y 25 subprocesos (`src/FonPrebel/Application/Execution/PhaseSubprocess.cs:12-48`; `src/FonPrebel/Application/Execution/SubprocessCatalog.cs:14-45`).

No es un bot desatendido: un analista opera la aplicación y confirma los pasos entre fases (`Specs/especificacion-fon-prebel.md:29-31`). La aplicación corre en una sola máquina y los archivos de trabajo viven en rutas locales (`Specs/especificacion-fon-prebel.md:33-36`).

## Diagrama de contexto

```mermaid
flowchart LR
    subgraph equipo["Equipo del analista (una sola máquina Windows)"]
        analista(["Analista de Fon Prebel"])
        sistema["<b>Fon Prebel</b><br/>Procesa pólizas de jubilados en cinco fases"]
        archivos[("Consolidado 1 y Consolidado 2<br/>archivos .xlsx locales")]
        salida[("Carpeta de salida local<br/>PDFs e informe")]
        base[("Base local SQLite<br/>configuración, lotes e historial")]
    end
    edge["Microsoft Edge + Outlook web<br/>(servicio externo de Microsoft)"]
    destinatarios(["Jubilados destinatarios<br/>(buzones de correo)"])
    analista -->|"Configura rutas y conexiones, y autoriza cada fase"| sistema
    sistema -->|"Lee la BASE y completa la PLANILLA"| archivos
    sistema -->|"Guarda un PDF cifrado por jubilado"| salida
    sistema -->|"Guarda configuración, lotes, fases y estados de envío"| base
    sistema -->|"Abre Edge con perfil propio e inicia sesión en Outlook web"| edge
    edge -->|"Envía a cada jubilado su PDF cifrado con la cédula"| destinatarios
    analista -->|"Completa el doble factor de Outlook en la ventana de Edge"| edge
```

## Actores y sistemas externos

| Actor o sistema | Rol | Integración | Propietario |
|---|---|---|---|
| Analista de Fon Prebel | Configura la aplicación, revisa las conexiones, autoriza la escritura y el envío, y completa el doble factor de Outlook | Interfaz WPF y ventana visible de Microsoft Edge (`src/FonPrebel/Application/Services/OutlookSessionService.cs:32-34`; `Specs/especificacion-fon-prebel.md:1798-1805`) | Operación de Fon Prebel (TBD) |
| Consolidado 1 (BASE) | Insumo de sólo lectura; la aplicación no lo modifica | Archivo `.xlsx` local en la ruta configurada (`Specs/especificacion-fon-prebel.md:45-48`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:21-22`) | Analista / operación |
| Consolidado 2 (PLANILLA) | Insumo que la aplicación completa y sobrescribe en las columnas de valores | Archivo `.xlsx` local en la ruta configurada (`Specs/especificacion-fon-prebel.md:50-52`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:24-25`) | Analista / operación |
| Microsoft Edge + Outlook web | Canal de ingreso y envío de correo; el banco no habilitó SMTP ni relay | Playwright sobre el Edge instalado en la máquina (canal `msedge`), perfil persistente local (`src/FonPrebel/Infrastructure/Outlook/PlaywrightOutlookBrowser.cs:28-33`; `PlaywrightOutlookBrowser.cs:49-53`; `Specs/especificacion-fon-prebel.md:1776-1781`) | Microsoft (servicio) / cuenta de correo del banco (TI) |
| Jubilados destinatarios | Reciben un correo individual con su PDF adjunto | Buzones de correo gestionados desde Outlook web (`Specs/especificacion-fon-prebel.md:1813-1818`) | Fon Prebel / operación |
| Base local SQLite | Persistencia local de configuración, lotes, ejecuciones, fases y destinatarios | EF Core 8 + `Microsoft.EntityFrameworkCore.Sqlite`; archivo `%LOCALAPPDATA%\FonPrebel\Database\FonPrebel.db` (`src/FonPrebel/Infrastructure/Database/AppDbContext.cs:18-30`; `src/FonPrebel/Infrastructure/Database/DatabaseSetup.cs:16,39`) | Datos del usuario de Windows que opera la aplicación |
| Base central SQL Server | Autenticación de la etapa final; no integrada en la versión 1.0.0 | Sin integración: la sección «Inicio de sesión» está deshabilitada (`src/FonPrebel/Presentation/ViewModels/LoginViewModel.cs:4-10`; `src/FonPrebel/Presentation/Navigation/SectionCatalog.cs:21`; `Specs/especificacion-fon-prebel.md:68-73`) | TI (pendiente) |

**Fuera del contexto:** SharePoint quedó retirado en la versión 0.32; la versión 1.0.0 trabaja con rutas locales y no tiene capa de acceso a la nube (`Specs/especificacion-fon-prebel.md:75-80`; `src/FonPrebel/Application/Interfaces/AppConfigurationKeys.cs:13-17`). El armado del consolidado a partir de archivos de pólizas está postergado (`Specs/especificacion-fon-prebel.md:63-67`).

Los detalles de configuración de rutas y credenciales viven en [configuración](../operations/config.md) y [autenticación y credenciales](../security/auth.md).

## Open questions

- Cuenta de correo del banco usada en Outlook web: quién la administra, quién valida su vigencia y cómo se rota — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2165-2177`).
- Fecha, responsable y alcance de la integración con la base central SQL Server — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:68-73`).
- Autorización de TI para acceder a Outlook web desde el equipo del analista — `TBD (owner: TBD)` (`Specs/especificacion-fon-prebel.md:2208-2213`).

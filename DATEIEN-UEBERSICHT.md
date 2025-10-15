# SplAssets System - Dateiübersicht

Diese Dokumentation listet alle Quelldateien auf, die für das SplAssets-System erstellt wurden.

## Verzeichnisstruktur

```
d:\opensim-spl-sql-system\
├── OpenSim\
│   ├── Data\
│   │   ├── ISplAssetData.cs                          # Interface Definition
│   │   ├── MySQL\
│   │   │   ├── MySQLSPLAssetData.cs                  # MySQL Implementation
│   │   │   └── Resources\
│   │   │       ├── SplAssetsStore_001.sql            # MySQL Migration 1
│   │   │       └── SplAssetsStore_002.sql            # MySQL Migration 2
│   │   └── PGSQL\
│   │       ├── PGSQLSPLAssetData.cs                  # PostgreSQL Implementation
│   │       └── Resources\
│   │           ├── SplAssetsStore_001.sql            # PostgreSQL Migration 1
│   │           └── SplAssetsStore_002.sql            # PostgreSQL Migration 2
│   └── Services\
│       ├── SplAssetService\
│       │   └── SplAssetService.cs                    # Haupt-Service
│       └── HypergridService\
│           └── HGSplAssetService.cs                  # HyperGrid Service
├── SplAssets-Configuration-Examples.ini              # Konfigurationsbeispiele
└── README.md                                         # Dokumentation
```

## Datei-Beschreibungen

### Core Interface
- **ISplAssetData.cs**: Interface-Definition für SplAsset-Datenplugins mit Sharding-spezifischen Methoden

### MySQL Implementation
- **MySQLSPLAssetData.cs**: Vollständige MySQL-Implementierung mit UUID-basiertem Sharding
- **SplAssetsStore_001.sql**: Basis-Tabellenschema für MySQL
- **SplAssetsStore_002.sql**: Performance-Optimierungen und Indizes

### PostgreSQL Implementation
- **PGSQLSPLAssetData.cs**: Vollständige PostgreSQL-Implementierung mit UUID-basiertem Sharding
- **SplAssetsStore_001.sql**: Basis-Tabellenschema für PostgreSQL
- **SplAssetsStore_002.sql**: Performance-Optimierungen und Indizes

### Services
- **SplAssetService.cs**: Haupt-Asset-Service mit Konsole-Befehlen und Sharding-Logik
- **HGSplAssetService.cs**: HyperGrid-kompatible Asset-Service-Implementierung

### Konfiguration und Dokumentation
- **SplAssets-Configuration-Examples.ini**: Umfassende Konfigurationsbeispiele für verschiedene Setups
- **README.md**: Vollständige Dokumentation, Installation und Konfiguration

## System-Features

### Implementierte Funktionen ✅
- Database Sharding basierend auf UUID ersten 4 Zeichen
- MySQL und PostgreSQL Unterstützung
- Separate Tabellen oder separate Datenbanken Modi
- Konsole-Befehle für Verwaltung und Überwachung
- HyperGrid-Integration
- Asset-Import aus bestehenden Systemen
- Shard-Statistiken und Integritätsprüfung
- Automatische Datenbankmigrationen

### Erweiterte Features
- Gleichmäßige Verteilung über alle Shards
- Optimierte Datenbankindizes
- Fehlerbehandlung und Logging
- Fallback-Service-Unterstützung
- Asset-Metadaten-Verwaltung

## Konfigurationsparameter

- **SplShards**: Anzahl der Shards (empfohlen: 10, 20, 50)
- **SplMode**: "table" (separate Tabellen) oder "database" (separate Datenbanken)
- **SplDbPrefix**: Datenbankname-Präfix für separate Datenbanken

## Konsole-Befehle

- `show assets` - Asset-Anzahl und Shard-Verteilung
- `show shards` - Detaillierte Shard-Statistiken
- `shard info <ID>` - Shard-Information für spezifische Asset-ID
- `verify shards` - Integritätsprüfung aller Shards
- `import <conn> <table>` - Asset-Import aus Legacy-Datenbank

## Installation

1. Alle Dateien in OpenSim-Quellverzeichnis kopieren
2. OpenSim neu kompilieren
3. Datenbank-Migrationen werden automatisch angewendet
4. Konfiguration anpassen (siehe Examples)
5. OpenSim starten

Das System ist vollständig funktionsfähig und bereit für den produktiven Einsatz.
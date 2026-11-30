# Mapa de la documentación

Punto de entrada único. Antes de leer o escribir cualquier documento de este
repositorio, este mapa dice qué manda cada uno y qué se hace cuando se
contradicen.

## 1. Qué manda cada documento

| Documento | Qué manda | Regla |
|---|---|---|
| `Specs/especificacion-fon-prebel.md` (v0.17) | **qué debe hacer** el sistema | Es la única fuente de requisitos. Ningún otro documento puede contradecirla. |
| `docs/diseno/*` | **cómo se decidió hacerlo** | Derivados de la spec; no pueden contradecirla ni al código. Si hay conflicto, gana la spec y se corrige el diseño. |
| `database/DatabaseDictionary.md` | **cómo es el esquema real** | Debe coincidir con las entidades y con `AppConfigurationKeys`. |
| `odd/tasks/fonprebel-app.md` | **en qué estado está el trabajo** | Estado, no requisitos. |
| El código | **qué está implementado** | Ante duda entre documento y código, el código es la verdad de lo que existe; el documento se corrige. |

## 2. Cómo se resuelve un conflicto

1. **Documento contra la spec:** gana la spec y se corrige el documento derivado.
2. **Documento contra el código:** el código describe lo que existe. El documento
   se corrige, salvo que el código esté equivocado: en ese caso es un defecto de
   implementación y se arregla en el código, no en el documento.
3. **Diseño contra diseño:** si dos documentos de `docs/diseno/` no coinciden, se
   corrige el que contradiga la spec o el código, no el más nuevo.
4. **Un pendiente del documento ya resuelto:** se reemplaza por la decisión
   vigente y se deja la nota de qué decisión la cerró.
5. **Un pendiente del negocio sin decisión:** se deja como pendiente, con la
   pregunta concreta y quién responde. No se inventa el valor.

## 3. Orden de lectura

1. `Specs/especificacion-fon-prebel.md` (la vigente; las anteriores están en
   `Specs/historico/` con su número de versión).
2. `docs/diseno/01-arquitectura.md` → `02-modelo-datos.md` → `03-pantallas.md` →
   `04-configuracion.md`, en ese orden.
3. `database/DatabaseDictionary.md` para el esquema.
4. `docs/guia-instalacion.md` para publicar y poner en marcha.
5. `odd/tasks/fonprebel-app.md` para saber qué falta.

## 4. Reglas de mantenimiento

- Ninguna afirmación de estado se escribe sin verificarla: si dice «no hay X
  escrito» o «nada está implementado», tiene que ser cierto en el repositorio.
- Cada documento de `docs/diseno/` empieza enlazando a este mapa.
- Lo retirado se marca con la versión y la decisión que lo retiró, y se dice cuál
  es el reemplazo. No se borra el historial dentro del documento.
- El estado de las tareas no se copia acá: vive en `odd/tasks/fonprebel-app.md`.

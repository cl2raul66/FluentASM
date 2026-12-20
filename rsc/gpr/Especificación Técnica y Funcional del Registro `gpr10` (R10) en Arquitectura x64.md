### Especificación Técnica y Funcional del Registro gpr10 (R10) en Arquitectura x64

El diseño de un lenguaje de programación o ensamblador estructurado exige separar la capa de abstracción sintáctica del código fuente (Frontend) de las reglas de codificación y silicio de la arquitectura física (Backend). En la arquitectura x64 (AMD64 / Intel 64), el registro de propósito general  **gpr10**  representa la variante del registro extendido denominado tradicionalmente  **R10**  (con sus subregistros R10D, R10W y R10B).  
Este documento establece la especificación técnica completa del registro gpr10, analizando la notación homogénea propuesta para el código fuente y las transformaciones binarias que el compilador debe ejecutar en el backend.

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

En la sintaxis del lenguaje, la nomenclatura histórica heterogénea se sustituye por un esquema de indexación uniforme (gpr0 a gpr15) combinado con un especificador explícito de rango de bits.

##### 1.1 Identificador Principal y Subregistros Admitidos

El registro  **gpr10**  ofrece cuatro variantes sintácticas válidas en función del tamaño del operando:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr10  (o gpr10:64),64 bits,R10,Acceso al registro completo de 64 bits (bits 63..0).  
gpr10:32,32 bits,R10D,Porción de 32 bits inferiores (bits 31..0).  
gpr10:16,16 bits,R10W,Porción de 16 bits inferiores (bits 15..0).  
gpr10:8,8 bits,R10B,Byte inferior (bits 7..0).

##### 1.2 Restricción Estática de gpr10:8..15

A diferencia de los registros heredados (gpr0 a gpr3), la notación  **gpr10:8..15**  es  **sintácticamente inválida** :

* **Error de análisis semántico** : El compilador debe emitir un error estático al detectar gpr10:8..15.  
* **Justificación técnica** : La arquitectura x64 no dispone físicamente de una celda de byte alto direccionable (equivalente a AH–DH) dentro del bloque de registros extendidos R8–R15.

#### 2\. Backend: Codificación Binaria y Mecánica de Silicio

El generador de código del ensamblador debe traducir las operaciones sobre gpr10 a los bytes de instrucción exigidos por la arquitectura x64.

##### 2.1 Codificación Binaria y Prefijo REX

* **Índice de Registro** : gpr10 posee el código binario de 4 bits  **1010b**  (decimal 10).  
* **Requisito Obligatorio del Prefijo REX** :  
* Los 3 bits inferiores (010b) se depositan en el campo ModR/M (reg o r/m) o en el byte SIB.  
* El bit superior (1b) se codifica en los bits de extensión del prefijo REX (REX.R, REX.B o REX.X).  
* Sin la inclusión del prefijo REX (o un prefijo VEX/EVEX), la CPU interpretaría la instrucción como dirigida a gpr2 (RDX).

##### 2.2 Reglas de Modificación de Bits en Silicio

* **Escritura en**  **gpr10:32** : Cualquier instrucción que escribe en los 32 bits inferiores desencadena una  **extensión a cero automática**  ( *zero-extension* ) en la unidad de registros, limpiando los bits 63..32 a cero.  
* **Escritura en**  **gpr10:16**  **y**  **gpr10:8** : Las escrituras sobre 16 o 8 bits  **preservan intactos**  los bits superiores no modificados.

#### 3\. Roles Operativos, Instrucciones y Usos Implícitos

##### 3.1 Ortogonalidad en el Conjunto de Instrucciones

A diferencia de gpr0 (RAX) o gpr1 (RCX), gpr10 no posee roles implícitos en las instrucciones de entero del x86 histórico, lo que le otorga una alta ortogonalidad para el asignador de registros.

##### 3.2 Excepción Crítica: La Interfaz syscall en Linux / POSIX

En el entorno de llamadas al sistema del kernel Linux en x64 (System V AMD64 ABI):

* La instrucción  **syscall**  destruye el contenido del registro gpr1 (RCX) para guardar la dirección de retorno (RIP).  
* Por esta razón, el  **cuarto argumento de la llamada al sistema**  se transfiere obligatoriamente en  **gpr10**  (R10), reemplazando la posición que gpr1 ocupa en las llamadas a funciones ordinarias.

#### 4\. Convenciones de Llamadas y ABI

##### 4.1 Clasificación del Registro

Convención ABI,Clasificación,Preservación de Estado  
System V AMD64 ABI  (Linux / macOS),Volátil ( Caller-saved ),El llamador debe guardar gpr10 si necesita conservar su contenido tras una función. Se usa además como puntero de cadena estática ( static chain pointer ) en lenguajes con funciones anidadas.  
Microsoft x64 ABI  (Windows),Volátil ( Caller-saved ),Registro temporal ( scratch register ). Puede ser modificado libremente por la función llamada.

##### 4.2 Implicaciones para el Asignador de Registros

Al no requerir preservación en el prólogo/epílogo de las funciones, gpr10 es un registro ideal para almacenar variables de vida corta, resultados intermedios de expresiones aritméticas y como canal de paso del cuarto parámetro en invocaciones directas al kernel.  

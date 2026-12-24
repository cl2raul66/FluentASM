### Especificación Técnica y Funcional del Registro gpr6 (RSI) en Arquitectura x64

La definición de una infraestructura de lenguaje de programación requiere deslindar la interfaz sintáctica expuesta al programador (Frontend) de las restricciones físicas y codificaciones binarias dictadas por el microprocesador (Backend). Dentro del conjunto de 16 registros de propósito general de la arquitectura x64 (AMD64 / Intel 64), el registro denominado  **gpr6**  en la sintaxis propuesta corresponde al histórico registro índice fuente ( *Source Index* , tradicionalmente conocido como RSI, ESI, SI o SIL).  
Este informe establece la especificación técnica formal para gpr6, detallando la gramática de sus subregistros en el código fuente y el comportamiento del compilador al gestionar su codificación binaria, operaciones de cadena implícitas y convenios de llamada a nivel del sistema operativo.

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

En la sintaxis propuesta, todos los registros de propósito general adoptan una nomenclatura homogénea gpr0–gpr15 combinada con un modificador de rango de bits expresado mediante dos puntos (:).

##### 1.1 Identificador Principal y Subregistros Válidos

El registro gpr6 ofrece cuatro formas sintácticas válidas según la precisión requerida por el operando:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr6  (o gpr6:64),64 bits,RSI,Acceso al registro completo de 64 bits (bits 63..0).  
gpr6:32,32 bits,ESI,Porción de 32 bits inferiores (bits 31..0).  
gpr6:16,16 bits,SI,Porción de 16 bits inferiores (bits 15..0).  
gpr6:8,8 bits,SIL,Byte inferior (bits 7..0).  
gpr6:8..15,Inválido,No existe,Rechazado en análisis sintáctico / Error de compilación.

##### 1.2 Regla Sintáctica de Invalidez para gpr6:8..15

A diferencia de los primeros cuatro registros (gpr0 a gpr3), que conservan los subregistros de byte alto heredados (AH, BH, CH, DH), el registro gpr6 no posee físicamente un subregistro para los bits 15..8.  
Cualquier intento de emplear la notación gpr6:8..15 en el código fuente debe ser rechazado por el analizador sintáctico del compilador ( *parser* ) con un error estático de tipo, evitando así la generación de código ambiguo o erróneo para el silicio.

#### 2\. Backend: Codificación Binaria y Mecánica de Silicio

La capa de generación de código del ensamblador y del compilador debe traducir los operandos basados en gpr6 a la representación en código máquina y adherirse a las reglas operativas del hardware.

##### 2.1 Codificación Binaria Interna

En el código máquina de 64 bits, dentro del byte  **ModR/M**  (en los campos reg o r/m) y en el byte de escala-índice-base ( **SIB** ), el registro gpr6 se codifica unívocamente mediante el valor binario de 3 bits  **110**  (índice 6).

##### 2.2 Reglas de Escritura y Modificación de Bits

Al ejecutar operaciones sobre las subsecciones de gpr6, la unidad aritmético-lógica (ALU) y el archivo de registros físicos ( *Physical Register File* ) aplican reglas diferenciadas según el tamaño del operando:

1. **Escritura en**  **gpr6:32** : Al escribir un resultado de 32 bits en gpr6:32, el hardware  **pone a cero automáticamente los 32 bits superiores**  (bits 63..32) de gpr6.  
2. **Escritura en**  **gpr6:16**  **y**  **gpr6:8** : Las escrituras de 16 u 8 bits  **preservan intactos**  los bits superiores no modificados (48 bits superiores en el caso de gpr6:16 y 56 bits en gpr6:8).  
3. **Requisito del Prefijo REX para**  **gpr6:8** : El acceso al byte inferior gpr6:8 (SIL) requiere obligatoriamente que el ensamblador emita un prefijo  **REX**  (rango 0x40 a 0x4F) en la instrucción máquina.

#### 3\. Usos Implícitos y Funciones en Hardware

Aunque gpr6 puede ser utilizado libremente para operaciones aritméticas y lógicas generales, la arquitectura x64 impone su presencia en instrucciones específicas:

##### 3.1 Puntero Fuente en Operaciones de Cadena y Bloques

En las instrucciones de manipulación de bloques de memoria (MOVS, LODS, CMPS), el registro gpr6 actúa implícitamente como el  **puntero al área de memoria de origen**  ( *Source Index* ):

* **MOVS**  **(Move String)** : Copia datos desde la dirección apuntada por gpr6 (gpr6 o DS:gpr6) hacia la dirección destino en gpr7 (gpr7 / EDI / RDI).  
* **LODS**  **(Load String)** : Carga datos desde la dirección gpr6 directamente hacia el acumulador gpr0.  
* **CMPS**  **(Compare String)** : Compara los datos en gpr6 contra los datos en gpr7.

Al ejecutar estas instrucciones junto con prefijos de repetición como REP (que utiliza gpr1 como contador), el procesador incrementa o decrementa automáticamente gpr6 tras cada iteración según el estado del flag de dirección (DF).

##### 3.2 Flexibilidad en Direccionamiento SIB

A diferencia del registro gpr4 (RSP), que no puede actuar como registro índice en el byte SIB, el registro gpr6 posee capacidades completas de direccionamiento:  
; Sintaxis propuesta: Direccionamiento memoria con base, índice escalado y desplazamiento  
MOV gpr0, \[gpr3 \+ gpr6\*8 \+ 0x20\]:64

En este esquema, gpr6 puede funcionar tanto de  **registro base**  como de  **registro índice**  multiplicado por factores de escala de 1, 2, 4 u 8\.

#### 4\. Rol en las Convenciones de Llamada (ABI)

El comportamiento de gpr6 al invocar funciones presenta una dicotomía relevante entre los sistemas operativos principales:

##### 4.1 System V AMD64 ABI (Linux, macOS, BSD)

* **Segundo argumento entero / puntero** : gpr6 se utiliza de forma estándar para transferir el  **segundo parámetro**  de entrada a una función.  
* **Clasificación** : Es un registro  **volátil (Caller-Saved)** . Las funciones llamadas pueden modificar gpr6 sin necesidad de restaurar su valor original antes de retornar.

##### 4.2 Microsoft x64 Calling Convention (Windows)

* **No utilizado para argumentos** : Windows utiliza gpr1 (RCX), gpr2 (RDX), gpr8 (R8) y gpr9 (R9) para los cuatro primeros argumentos.  
* **Clasificación** : gpr6 está clasificado como un registro  **no volátil (Callee-Saved)** . Si una función llamada modifica gpr6, tiene la obligación de preservar su contenido en la pila al ingresar y restaurarlo antes de ejecutar RET.

#### 5\. Resumen de Especificación para la Implementación

Componente,Especificación del Lenguaje  
Sintaxis Base,"gpr6 (64 bits), gpr6:32, gpr6:16, gpr6:8."  
Subregistro Inválido,gpr6:8..15 genera error estático de sintaxis.  
Código Binario,110 (ModR/M y SIB).  
Rol Implícito,Puntero fuente ( Source Index ) en MOVS/LODS/CMPS.  
Comportamiento ABI,Volátil/2º Arg en System V; No volátil ( Callee-Saved ) en Windows x64.  

### Especificación Técnica y Funcional del Registro gpr9 (R9) en Arquitectura x64

El diseño de un lenguaje de programación o ensamblador moderno exige una estricta separación entre la sintaxis expuesta al desarrollador (Frontend) y los mecanismos de codificación binaria y física dictados por el silicio (Backend). Dentro del conjunto de 16 registros de propósito general de la arquitectura x64, el registro  **gpr9**  corresponde al registro extendido introducido por la arquitectura AMD64 conocido tradicionalmente como R9.  
Este documento constituye la especificación técnica formal de gpr9, detallando cómo se define sintácticamente en el lenguaje y cómo el backend del compilador debe traducir sus subregistros, gestionar el prefijo REX y aplicar las reglas de paso de parámetros de la ABI.

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

En la sintaxis propuesta, todos los registros de propósito general se identifican mediante una convención limpia e indexada numéricamente (gpr0 a gpr15), eliminando la heterogeneidad de los nombres históricos de x86.

##### 1.1 Identificador Principal y Mapeo de Subregistros

El registro  **gpr9**  se direcciona explícitamente según el ancho del operando mediante el modificador :rango:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr9  (o gpr9:64),64 bits,R9,Registro completo de 64 bits (bits 63..0).  
gpr9:32,32 bits,R9D,Porción inferior de 32 bits (bits 31..0).  
gpr9:16,16 bits,R9W,Porción inferior de 16 bits (bits 15..0).  
gpr9:8,8 bits,R9B,Byte inferior (bits 7..0).  
gpr9:8..15,Inválido,N/A,Sintácticamente prohibido.  No existe representación física en el hardware.

##### 1.2 Invalidez Sintáctica Estática de gpr9:8..15

A diferencia de los registros heredados gpr0 a gpr3 (que corresponden a RAX, RCX, RDX y RBX), el registro gpr9 no posee una porción direccionable de byte alto (bits 15..8).  
En el frontend del ensamblador, cualquier intento de escribir gpr9:8..15 debe ser rechazado inmediatamente en la fase de análisis léxico/sintáctico mediante un error de compilación estático.

##### 1.3 Homogeneidad y Análisis Estático

La notación gpr9:rango simplifica el desarrollo de compiladores y herramientas de análisis de código:

* **Ortogonalidad de tipos** : Elimina la necesidad de mapear tablas con nombres dispares como R9D o R9B.  
* **Análisis de amplitud** : El parser puede determinar el tamaño exacto del operando directamente leyendo el valor entero posterior a los dos puntos.

#### 2\. Backend: Codificación Binaria, Prefijo REX y Mecánica de Silicio

La capa del generador de código traduce las expresiones sintácticas gpr9 a los bytes de instrucción requeridos por el microprocesador.

##### 2.1 Codificación Binaria e Integración del Prefijo REX

En el código máquina de x64, las instrucciones direccionan los registros mediante campos de 3 bits (lo que limita el acceso nativo a 8 registros). Para acceder a gpr9, la arquitectura x64 requiere de forma obligatoria la presencia de un  **prefijo REX**  (rango 0x40 a 0x4F).

1. **Índice Base** : El registro gpr9 utiliza el índice binario base  **001**  (el mismo valor base que gpr1 / RCX).  
2. **Extensión REX** : El prefijo REX aporta el cuarto bit de extensión (bit R, X o B del prefijo REX según la posición del registro en el byte ModR/M o SIB). Al activarse dicho bit en 1, el índice binario efectivo se transforma en  **1001b**  (valor decimal 9).

##### 2.2 Reglas de Modificación de Bits en Silicio

Al ejecutar instrucciones de escritura sobre los distintos subregistros de gpr9, la unidad aritmético-lógica (ALU) aplica los siguientes comportamientos físicos:

* **Escritura en**  **gpr9:32** : Al escribir en los 32 bits inferiores, el procesador  **aplica automáticamente extensión a cero**  ( *zero-extension* ) sobre los 32 bits superiores (bits 63..32). Este diseño elimina las dependencias falsas de datos ( *data hazards* ) en procesadores superescalares.  
* **Escritura en**  **gpr9:16**  **y**  **gpr9:8** : Las escrituras sobre las porciones de 16 y 8 bits  **preservan intactos**  los bits superiores no modificados (bits 63..16 y 63..8 respectivamente).

##### 2.3 Ortogonalidad Funcional en Hardware

A diferencia de gpr0 (acumulador), gpr1 (contador de bucles) o gpr4 (puntero de pila), el registro gpr9 es completamente  **ortogonal en el conjunto de instrucciones de la CPU** . No existen instrucciones heredadas en el conjunto x86 que utilicen gpr9 de forma implícita.

#### 3\. Convención de Llamadas (ABI) y Asignación de Registros

Aunque el hardware trate a gpr9 de forma ortogonal, las convenciones de llamadas a nivel de sistema operativo asignan a gpr9 un rol fundamental en el paso de argumentos a funciones.

##### 3.1 Dicotomía ABI entre System V AMD64 y Microsoft x64

El compilador debe mapear gpr9 según la plataforma de destino:

* **System V AMD64 ABI (Linux, macOS, BSD)** : gpr9 es el registro asignado para transferir el  **6.º argumento entero o puntero**  en una llamada a función (secuencia: gpr7, gpr6, gpr2, gpr1, gpr8, gpr9).  
* **Microsoft x64 Calling Convention (Windows)** : gpr9 es el registro asignado para transferir el  **4.º argumento entero o puntero**  en una llamada a función (secuencia: gpr1, gpr2, gpr8, gpr9).

##### 3.2 Clasificación de Volatilidad ( *Caller-Saved* )

En ambas convenciones de llamada estándar, gpr9 se clasifica como un registro  **volátil**  ( *scratch*  /  *caller-saved* ). Las funciones invocadas pueden modificar el contenido de gpr9 sin necesidad de restaurar su valor original antes de retornar, por lo que la función llamadora es responsable de preservar su contenido si lo necesita con posterioridad.  

### Especificación Técnica y Funcional del Registro gpr12 (R12) en Arquitectura x64

El diseño de un ensamblador moderno exige una estricta separación de responsabilidades entre la sintaxis expuesta al desarrollador (Frontend) y los mecanismos de codificación binaria y microarquitectura dictados por el hardware (Backend). En la arquitectura x64 (AMD64 / Intel 64), el registro de propósito general identificado en la sintaxis propuesta como  **gpr12**  corresponde al registro extendido de 64 bits  **R12** , introducido originalmente en la expansión de la arquitectura de 8 a 16 registros de propósito general.  
A diferencia de los registros heredados de 32 bits (gpr0 a gpr7), gpr12 es un registro de diseño moderno y ortogonal. Este documento establece la especificación técnica completa de gpr12, abordando tanto la definición sintáctica y de subregistros en el código fuente como los requerimientos de codificación binaria, estructuras ModR/M-SIB y reglas de preservación en la interfaz de binarios de aplicación (ABI).

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

La sintaxis del lenguaje abstrae las nomenclaturas heredadas (R12, R12D, R12W, R12B) mediante un esquema homogéneo basado en el identificador base gpr12 y un modificador explícito de precisión de bits.

##### 1.1 Identificador Principal y Subregistros

El registro  **gpr12**  ofrece cuatro accesos sintácticos válidos según la resolución del operando:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr12  (o gpr12:64),64 bits,R12,Acceso al registro completo de 64 bits (bits 63..0).  
gpr12:32,32 bits,R12D,Porción de 32 bits inferiores (bits 31..0).  
gpr12:16,16 bits,R12W,Porción de 16 bits inferiores (bits 15..0).  
gpr12:8,8 bits,R12B,Byte inferior (bits 7..0).

##### 1.2 Invalidez Sintáctica de gpr12:8..15

La notación de byte alto  **gpr12:8..15**  no representa un registro físicamente direccionable dentro de la arquitectura x64.

* **Restricción de Arquitectura** : Los subregistros de byte alto (AH, BH, CH, DH, mapeados como gpr0:8..15 a gpr3:8..15) solo existen en los cuatro registros heredados. En el espacio de codificación binaria de x64, la presencia del prefijo REX —requerido obligatoriamente para acceder a los registros extendidos gpr8 a gpr15— reinterpreta los códigos de subregistro de byte alto como accesos a los bytes bajos de los registros de puntero y fuente (gpr4:8, gpr5:8, gpr6:8, gpr7:8).  
* **Regla del Frontend** : El analizador sintáctico del compilador debe marcar gpr12:8..15 como un error estático de compilación ( *Invalid Subregister Range* ), evitando la emisión de código máquina ambiguo o inválido.

#### 2\. Backend: Codificación Binaria y Mecánica de Silicio

El generador de código debe traducir la sintaxis limpia gpr12 a los formatos binarios y estructuras de operandos que el procesador interpreta durante la etapa de decodificación.

##### 2.1 Codificación Binaria y Requerimiento de Prefijo REX

En el código máquina de x64, el índice de registro para gpr12 es  **12 (binario**  **1100b**  **)** . Debido a que los campos tradicionales reg y r/m en el byte ModR/M poseen únicamente 3 bits (capaces de codificar del 0 al 7), el acceso a gpr12 exige el uso de un  **prefijo REX** :

* **Bit Extensión** : El bit REX.R, REX.B o REX.X (según si gpr12 actúa como registro destino, operando de memoria/base o índice) debe establecerse en 1\.  
* **Campo Base en ModR/M / SIB** : Los 3 bits inferiores del índice 1100b corresponden a  **100b**  (4 decimal). Combinado con el bit de extensión REX en 1, la CPU decodifica de forma unívoca el registro 12 (gpr12).

##### 2.2 Particularidad en Direccionamiento de Memoria (Excepción SIB)

Dado que los 3 bits inferiores de la codificación de gpr12 son 100b (el mismo patrón utilizado por gpr4 / RSP), se genera una interacción especial con la estructura de direccionamiento ModR/M:

1. **Requerimiento del Byte SIB** : Cuando gpr12 se utiliza como registro base en un direccionamiento indirecto de memoria (por ejemplo gpr12), el byte ModR/M especifica r/m \= 100b. En la arquitectura x86/x64, el valor 100b en r/m es una señal estricta del hardware que indica que la instrucción  **contiene obligatoriamente un byte SIB (Scale-Index-Base)**  suplementario.  
2. **Generación de Código** : El ensamblador debe emitir automáticamente el byte SIB asignando el campo Base \= 100b (con REX.B \= 1\) y Index \= 100b (con REX.X \= 0, indicando ausencia de registro índice RSP/gpr4).

##### 2.3 Reglas de Modificación de Bits en Silicio

Al ejecutar operaciones de escritura sobre las distintas porciones de gpr12, la unidad aritmético-lógica (ALU) aplica los siguientes comportamientos de silicio:

* **Escritura en**  **gpr12:32** : Cualquier instrucción que tiene como destino gpr12:32 desata una  **extensión a cero automática**  ( *zero-extension* ) de los bits 63..32 superiores. El hardware limpia automáticamente la mitad superior del registro de 64 bits para eliminar dependencias parciales de registro en el pipeline fuera de orden.  
* **Escritura en**  **gpr12:16**  **y**  **gpr12:8** : Las escrituras sobre gpr12:16 y gpr12:8  **preservan intactos**  los bits superiores no modificados (bits 63..16 y bits 63..8 respectivamente).

##### 2.4 Ortogonalidad de Silicio y Ausencia de Usos Implícitos

A diferencia de los registros heredados (gpr0 a gpr7), el registro gpr12 fue diseñado bajo principios de ortogonalidad pura:

* **Sin instrucciones dedicadas** : Ninguna instrucción del conjunto x64 (como MUL, DIV, LOOP, CPUID o SYSCALL) exige o modifica de forma implícita el registro gpr12.  
* **Propósito General Puro** : Funciona como un acumulador o puntero neutro para operaciones aritméticas, lógicas y de memoria avanzadas.

##### 2.5 Clasificación en la Convención de Llamadas (ABI)

En las interfaces de binarios de aplicación estándar para x64, gpr12 tiene un rol estrictamente preservado:

* **System V AMD64 ABI (Linux / macOS)** : gpr12 está clasificado como un registro  **conservado por la función llamada (**  ***Callee-Saved***  **/ No Volátil)** . Si una rutina modifica gpr12, debe respaldar su valor original en la pila durante el prólogo y restaurarlo en el epílogo antes de retornar.  
* **Microsoft x64 Calling Convention (Windows)** : Al igual que en System V, gpr12 es un registro  **no volátil (**  ***Callee-Saved***  **)** . La rutina llamada es responsable de preservar su contenido a lo largo de la ejecución.


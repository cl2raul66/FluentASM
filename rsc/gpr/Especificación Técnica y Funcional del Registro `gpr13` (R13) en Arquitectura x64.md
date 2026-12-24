### Especificación Técnica y Funcional del Registro gpr13 (R13) en Arquitectura x64

El diseño de una sintaxis moderna para ensamblador requiere una separación formal y rigurosa entre la representación de alto nivel expuesta al programador (Frontend) y las complejidades binarias y de hardware que gestiona el generador de código (Backend). Dentro de la arquitectura x64 (AMD64 / Intel 64), el registro identificado en la sintaxis propuesta como  **gpr13**  corresponde al registro general extendido de 64 bits  **R13** , introducido originalmente en la expansión a 64 bits ( *Long Mode* ).  
Este documento establece la especificación técnica completa del registro gpr13, analizando la estructura sintáctica de sus subregistros, su codificación binaria en el juego de instrucciones, sus peculiaridades en los modos de direccionamiento a memoria en silicio y su comportamiento en las convenciones de llamada estándar.

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

En el Frontend del lenguaje, la serie de registros de propósito general adopta una notación numérica homogénea (gpr0 a gpr15) combinada con un modificador explícito de tamaño o rango de bits. Esta notación elimina la fragmentación histórica de los nombres x86/x64 y proporciona un modelo uniforme.

##### 1.1 Identificador Principal y Subregistros de gpr13

El registro gpr13 ofrece cuatro formas válidas de acceso sintáctico en función del ancho del operando:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr13  (o gpr13:64),64 bits,R13,Acceso al registro completo de 64 bits (bits 63..0).  
gpr13:32,32 bits,R13D,Porción de 32 bits inferiores (bits 31..0).  
gpr13:16,16 bits,R13W,Porción de 16 bits inferiores (bits 15..0).  
gpr13:8,8 bits,R13B,Byte inferior (bits 7..0).  
gpr13:8..15,—,—,Estáticamente Inválido . Produce un error de compilación.

##### 1.2 Restricción Estática de Byte Alto (gpr13:8..15)

A diferencia de los primeros cuatro registros de la arquitectura (gpr0 a gpr3), los registros extendidos (gpr8 a gpr15) no poseen un subregistro histórico de byte alto (como AH o CH).  
Además, en el Backend de la arquitectura x64, la presencia del prefijo REX (requerido para direccionar gpr13) deshabilita físicamente el acceso a los bytes altos tradicionales (AH, BH, CH, DH). Por ende, cualquier intento de escribir o leer la sintaxis gpr13:8..15 debe ser interceptado por el analizador sintáctico del Frontend como un error estático de compilación.

#### 2\. Backend: Codificación Binaria, Excepción ModR/M y Mecánica de Silicio

La capa del ensamblador traduce las expresiones sintácticas de gpr13 a secuencias de bytes ejecutables por el procesador, gestionando los bits de extensión del prefijo REX y las particularidades del decodificador de instrucciones.

##### 2.1 Codificación Binaria y el Prefijo REX

Dentro de la estructura de las instrucciones x64, los campos de selección de registro en el byte ModR/M o en el byte SIB constan de 3 bits, permitiendo direccionar originalmente 8 registros (índices 000b a 111b).  
Para acceder a gpr13:

1. **Índice Base** : El registro R13 utiliza el índice base 5 (101b).  
2. **Bit de Extensión** : Se requiere la presencia obligatoria de un prefijo REX (o prefijo VEX/EVEX en instrucciones vectoriales) con el bit de extensión correspondiente activado (REX.R \= 1 para el campo reg, REX.B \= 1 para el campo r/m o base SIB, o REX.X \= 1 para el índice SIB).  
3. **Identificador de 4 bits** : La combinación del bit de extensión con los 3 bits base forma el índice de 4 bits 1101b (13 en decimal).

##### 2.2 Excepción Especial de Direccionamiento ModR/M (gpr13)

Una de las particularidades más críticas que debe gestionar el Backend del ensamblador radica en la decodificación del byte ModR/M para el registro gpr13:

* En la arquitectura AMD64/Intel64, cuando el campo de modo es mod \= 00 y el campo de registro/memoria es r/m \= 101b (con REX.B \= 1 seleccionando R13), la arquitectura  **no interpreta**  la instrucción como un direccionamiento indirecto simple R13.  
* En su lugar, el hardware reserva la combinación mod \= 00, r/m \= 101b para el modo de direccionamiento relativo al puntero de instrucciones  **RIP \+ disp32**  (o desplazamiento directo de 32 bits).  
* **Solución del Ensamblador** : Para codificar un direccionamiento indirecto a memoria sin desplazamiento explícito que utilice gpr13 como base (gpr13), el ensamblador debe emitir automáticamente el modo mod \= 01 (modo registro indirecto con desplazamiento de 8 bits) y forzar un byte de desplazamiento igual a cero (0x00). De este modo, gpr13 se codifica internamente en código máquina como R13 \+ 0\.

##### 2.3 Reglas de Modificación de Bits en Silicio

Al ejecutar operaciones que escriben sobre subregistros de gpr13, el procesador aplica las reglas estándar de la arquitectura de 64 bits:

* **Escritura en**  **gpr13:32** : La ALU escribe el valor de 32 bits en la porción inferior y  **aplica extensión a cero automática**  sobre los 32 bits superiores (bits 63..32). Esta operación elimina dependencias falsas entre registros en el motor de ejecución fuera de orden.  
* **Escritura en**  **gpr13:16**  **y**  **gpr13:8** : Las escrituras sobre las porciones de 16 o 8 bits  **preservan intactos**  los bits superiores del registro (bits 63..16 o bits 63..8, respectivamente).

#### 3\. Ortogonalidad Operacional y Ausencia de Usos Implícitos Heredados

A diferencia de los registros tradicionales (gpr0 a gpr7), que heredan roles implícitos fijados en las arquitecturas de 8 y 16 bits (como los roles de acumulador de gpr0, contador de gpr1, o puntero de pila de gpr4),  **gpr13**  **es un registro completamente ortogonal** :

1. **Diseño Generalista** : No existe ninguna instrucción dentro del juego de instrucciones x64 básico que exija el uso implícito u obligatorio de gpr13.  
2. **Indexación Flexible** : Puede actuar indistintamente como registro de datos, operando de cálculo aritmético-lógico, registro base o registro índice dentro de la estructura de direccionamiento SIB (base \+ índice × escala \+ desplazamiento).

#### 4\. Clasificación en las Convenciones de Llamada (ABI)

A nivel de software y sistemas operativos, el comportamiento de gpr13 en las llamadas a funciones está estrictamente normalizado por las convenciones de interfaz binaria de aplicación (ABI):

##### 4.1 System V AMD64 ABI (Linux, macOS, BSD)

* **Clasificación** : Registro  **No Volátil / Conservado por la Función**  ( *Callee-Saved* ).  
* **Regla de Preservación** : Si una función escrita en el lenguaje modifica el contenido de gpr13, el código generado por el compilador debe preservar obligatoriamente su valor inicial (almacenándolo en la pila mediante PUSH) y restaurarlo antes de retornar (POP).

##### 4.2 Microsoft x64 Calling Convention (Windows)

* **Clasificación** : Registro  **No Volátil / Conservado por la Función**  ( *Callee-Saved* ).  
* **Regla de Preservación** : Coincide con la especificación System V; la función llamada es responsable de salvar y restaurar el valor de gpr13 en el marco de pila si decide utilizarlo.

#### 5\. Matriz Síntesis de Especificación Técnica

Dimensión,Especificación del Registro gpr13  
Identificador sintáctico,"gpr13 (64 bits), gpr13:32, gpr13:16, gpr13:8."  
Equivalente x64,"R13 (R13D, R13W, R13B)."  
Codificación Binaria,Índice base 101b \+ Bit REX (REX.R/B/X \= 1\)  \$\\rightarrow\$  1101b (13d).  
Excepción ModR/M,"mod=00, r/m=101b codifica RIP+disp32. gpr13 requiere mod=01 con disp8=0."  
Modificación de 32 bits,Extensión a cero automática sobre los bits 63..32.  
Usos implícitos de HW,Ninguno (Registro de propósito general puro).  
Rol en ABI (System V / Windows),No Volátil / Preservado ( Callee-Saved ).  

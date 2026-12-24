### Especificación Técnica y Funcional del Registro gpr11 (R11) en Arquitectura x64

El diseño de una sintaxis moderna para un ensamblador o compilador requiere desvincular la nomenclatura arbitraria e histórica de los procesadores de las reglas mecánicas del silicio. En la arquitectura x64 (AMD64 / Intel 64), el registro de propósito general identificado en la sintaxis propuesta como  **gpr11**  corresponde al registro extendido de 64 bits  **R11**  (y sus subregistros asociados R11D, R11W, R11B).  
Este informe técnico detalla la especificación formal del registro gpr11, separando la capa sintáctica expuesta al desarrollador ( **Frontend** ) de la capa de codificación binaria y reglas del microprocesador ( **Backend** ).

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

La sintaxis del lenguaje proporciona un acceso estructurado y homogéneo a los 16 registros de propósito general (gpr0 a gpr15). El registro gpr11 sigue el esquema estándar de indexación de tamaño mediante el modificador de rango de bits.

##### 1.1 Identificador Principal y Subregistros Válidos

En la sintaxis propuesta, el registro  **gpr11**  permite los siguientes accesos válidos según la precisión del operando:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr11  (o gpr11:64),64 bits,R11,Acceso al registro completo de 64 bits (bits 63..0).  
gpr11:32,32 bits,R11D,Porción de 32 bits inferiores (bits 31..0).  
gpr11:16,16 bits,R11W,Porción de 16 bits inferiores (bits 15..0).  
gpr11:8,8 bits,R11B,Byte inferior (bits 7..0).

##### 1.2 Invalidez Sintáctica de gpr11:8..15

A diferencia de los primeros cuatro registros del sistema (gpr0 a gpr3), la sintaxis  **gpr11:8..15**  constituye un  **error sintáctico y semántico estático** :

* **Razón estructural** : En la arquitectura x64 no existen subregistros físicamente direccionables para los bits 15..8 dentro de la serie de registros extendidos (gpr8 a gpr15).  
* **Acción del analizador léxico/sintáctico** : El compilador debe rechazar cualquier instrucción que intente utilizar gpr11:8..15 durante la fase de análisis inicial.

##### 1.3 Homogeneidad y Ortogonalidad Sintáctica

1. **Unificación de Nombres** : Elimina la necesidad de recordar sufijos alfanuméricos desiguales (R11D, R11W, R11B) al estandarizar el sufijo :ancho (:32, :16, :8).  
2. **Claridad de Operando** : La sintaxis refleja explícitamente el tamaño de la operación en el código fuente, facilitando la verificación estática de tipos.

#### 2\. Backend: Codificación Binaria y Mecánica de Silicio

El backend del compilador traduce las instrucciones declaradas sobre gpr11 a la representación binaria exacta exigida por el procesador x64.

##### 2.1 Codificación Binaria y Prefijo REX

Al pertenecer a la extensión de registros de 64 bits introducida por AMD64:

* **Índice binario base** : gpr11 utiliza la combinación binaria  **011**  (3 decimal).  
* **Extensión REX** : Para direccionar gpr11 en lugar de gpr3 (RBX), la instrucción debe incluir de forma obligatoria un  **prefijo REX**  con el bit de extensión correspondiente habilitado (REX.R \= 1, REX.B \= 1 o REX.X \= 1 según la posición del operando en ModR/M o SIB).  
* **Patrón binario efectivo** : El procesador interpreta la combinación del bit de extensión REX y el índice 011 como el índice de registro  **1011b**  (11 decimal).

##### 2.2 Reglas de Modificación de Bits en Silicio

El archivo de registros de la CPU aplica comportamientos diferenciados según la porción de gpr11 sobre la que se escriba:

1. **Escritura sobre**  **gpr11:32** : Al modificar los 32 bits inferiores, el hardware aplica  **extensión a cero automática**  ( *zero-extension* ) sobre los bits 63..32 superiores.  
2. **Escritura sobre**  **gpr11:16**  **y**  **gpr11:8** : Las escrituras sobre estas porciones  **preservan intactos**  los bits superiores no afectados (48 y 56 bits superiores respectivamente).

##### 2.3 Usos Implícitos del Hardware

Aunque gpr11 es ortogonal en la gran mayoría de las instrucciones aritmético-lógicas, presenta un uso implícito crítico a nivel de sistema operativo e instrucción de silicio:

* **Instrucción de Transición de Sistema**  **syscall** :  
* Al ejecutar la instrucción binaria syscall para entrar al núcleo del sistema operativo (kernel), la CPU  **almacena automáticamente el contenido del registro de banderas**  **RFLAGS**  **dentro de**  **gpr11**  **(**  **R11**  **)**  antes de transferir el control.  
* La instrucción complementaria sysret restaura el registro RFLAGS directamente desde gpr11.  
* **Implicación para el compilador** : En la frontera de llamadas a sistema, el contenido previo de gpr11 es destruido por el hardware.

##### 2.4 Convención de Llamadas (ABI)

En las convenciones de llamada estándar de 64 bits:

* **System V AMD64 ABI (Linux / macOS)** : gpr11 es clasificado como un registro  **volátil**  ( *scratch / caller-saved* ). No requiere ser preservado por la función llamada. Se utiliza ampliamente en enlaces dinámicos (stubs PLT).  
* **Microsoft x64 Calling Convention (Windows)** : gpr11 es igualmente clasificado como registro  **volátil**  ( *caller-saved* ), utilizado como espacio temporal scratch durante la ejecución.

#### 3\. Matriz de Resumen Técnico para gpr11

Dimensión,Especificación  
Identificador Sintáctico,"gpr11 (64b), gpr11:32, gpr11:16, gpr11:8"  
Subregistro 8..15,gpr11:8..15 →  Inválido (Error Estático)  
Registro Físico x64,"R11 (R11D, R11W, R11B)"  
Índice Binario Efectivo,1011b (Bit REX \= 1 \+ Índice 011b)  
Escritura en 32 bits,Extensión a cero automática (bits 63..32)  
Uso Implícito en Silicio,Almacenamiento de RFLAGS en instrucción syscall  
Clasificación ABI,Volátil /  Caller-Saved  (Linux y Windows)  

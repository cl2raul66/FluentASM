### Especificación Técnica y Funcional del Registro gpr14 (R14) en Arquitectura x64

La separación clara entre el nivel de representación del lenguaje (Frontend) y los mecanismos de emisión de código binario y ejecución en hardware (Backend) es indispensable para la construcción de compiladores y ensambladores robustos. Dentro del conjunto de registros de propósito general extendidos de la arquitectura x64 (AMD64 / Intel 64), el registro asignado a la notación  **gpr14**  corresponde al registro físico  **R14** .  
Este documento constituye la especificación técnica completa del registro gpr14, desglosando la estructura de sus subregistros en la sintaxis del fuente y detallando los requisitos de codificación binaria y convenciones operativas administrados por el compilador.

#### 1\. Frontend: Especificación Sintáctica y Modelo de Subregistros

La sintaxis del lenguaje elimina las nomenclaturas históricas inconsistentes y adopta una notación numérica homogénea (gpr0 a gpr15) combinada con un modificador de precisión de bits.

##### 1.1 Identificador Principal y Subregistros

El registro gpr14 proporciona cuatro formas sintácticas válidas según el ancho del operando:  
Sintaxis Propuesta,Ancho de Bits,Registro x64 Tradicional,Descripción Sintáctica y Rango de Bits  
gpr14  (o gpr14:64),64 bits,R14,Acceso completo al registro de 64 bits (bits 63..0).  
gpr14:32,32 bits,R14D,Porción inferior de 32 bits (bits 31..0).  
gpr14:16,16 bits,R14W,Porción inferior de 16 bits (bits 15..0).  
gpr14:8,8 bits,R14B,Byte inferior (bits 7..0).

##### 1.2 Restricción Sintáctica Absoluta: Invalidez de gpr14:8..15

A diferencia de los primeros cuatro registros (gpr0 a gpr3), la notación  **gpr14:8..15**  (byte alto) es  **sintácticamente inválida y prohibida por el analizador semántico** . La arquitectura x64 no posee físicamente una vía de direccionamiento para los bits 15..8 de los registros extendidos (R8–R15). El compilador debe emitir un error de compilación inmediato si detecta el uso de gpr14:8..15.

##### 1.3 Homogeneidad del Frontend

1. **Notación Uniforme** : El acceso a gpr14 sigue idéntica estructura ortogonal que los demás registros extendidos, evitando sufijos heterogéneos como D, W o B.  
2. **Claridad de Tipo** : La notación gpr14:ancho explicita la precisión operativa en la instrucción, facilitando la verificación estática de tipos.

#### 2\. Backend: Codificación Binaria y Mecánica en Silicio

La capa de generación de código traduce las instrucciones sobre gpr14 a las estructuras de bytes en código máquina aceptadas por el procesador.

##### 2.1 Codificación Binaria y Requerimiento de Prefijo REX

En el espacio de direcciones de registros de x64, los registros extendidos (R8 a R15) poseen un índice de 4 bits. Para gpr14, el índice binario es  **1110**  (14 en decimal).

* **Byte ModR/M / SIB** : Los 3 bits inferiores del índice (110b, equivalente al índice 6\) se ubican en los campos reg o r/m de los bytes de modulación.  
* **Prefijo REX obligatorio** : Para activar el cuarto bit (bit de extensión), toda instrucción que acceda a gpr14 requiere obligatoriamente un prefijo REX (0x40–0x4F):  
* **REX.R \= 1** : Si gpr14 actúa como el operando de registro primario en ModR/M.  
* **REX.B \= 1** : Si gpr14 actúa como el operando base o dirección de memoria en ModR/M o SIB.  
* **REX.X \= 1** : Si gpr14 actúa como registro índice en la estructura SIB.

##### 2.2 Incompatibilidad Física entre Prefijos REX y Bytes Altos

El uso de cualquier prefijo REX en una instrucción reinterpreta las codificaciones de registros de 8 bits: los códigos que tradicionalmente referenciaban a los bytes altos (AH, CH, DH, BH) pasan a direccionar los bytes bajos extendidos (SIL, DIL, BPL, SPL). Por lo tanto, resulta físicamente imposible combinar gpr14 con un byte alto tradicional en la misma instrucción binaria.

##### 2.3 Reglas de Escritura sobre Silicio

1. **Extensión a Cero en**  **gpr14:32** : Al escribir sobre la porción gpr14:32, la unidad lógica del procesador borra automáticamente los 32 bits superiores (bits 63..32). Esto destruye las dependencias de datos previas sobre la mitad alta del registro, optimizando la ejecución especulativa en el pipeline.  
2. **Preservación en**  **gpr14:16**  **y**  **gpr14:8** : Las escrituras en las porciones de 16 y 8 bits modifican únicamente los bits asignados, manteniendo intactos los bits restantes (bits 63..16 y 63..8 respectivamente).

#### 3\. Rol Operativo y Convención de Llamadas (ABI)

##### 3.1 Ortogonalidad Total

El registro gpr14 no posee funciones implícitas fijadas en el hardware microestructural. A diferencia de gpr0 (acumulador), gpr1 (contador) o gpr4 (puntero de pila), gpr14 es un registro totalmente ortogonal que puede ser empleado para cualquier cálculo de propósito general, direccionamiento de memoria o almacenamiento temporal.

##### 3.2 Clasificación en las Convenciones de Llamadas (ABI)

En el diseño de software para sistemas operativos x64, gpr14 está categorizado formalmente como un registro  **no volátil o preservado por el destinatario (**  ***Callee-Saved***  **)** :

* **System V AMD64 ABI (Linux, macOS, BSD)** : gpr14 (R14) es un registro  *callee-saved* . Si una función modifica gpr14, debe preservar su valor original en la pila (PUSH) al ingresar y restaurarlo (POP) antes de retornar.  
* **Microsoft x64 ABI (Windows)** : De manera idéntica, gpr14 es considerado un registro no volátil.

Esta característica convierte a gpr14 en un registro idóneo para que los asignadores de registros ( *register allocators* ) del compilador mantengan variables locales de larga duración a través de múltiples llamadas a funciones.  
